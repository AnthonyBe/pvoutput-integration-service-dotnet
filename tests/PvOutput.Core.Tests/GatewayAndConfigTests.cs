using System.Net;
using System.Net.Security;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PvOutput.Core.Config;
using PvOutput.Core.Powerwall;

namespace PvOutput.Core.Tests;

public class PowerwallClientTests
{
    private sealed class Gateway : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public string? LoginBody;
        public Queue<HttpStatusCode> AggregateCodes { get; } = new();
        public bool LoginSetsCookie = true;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var path = r.RequestUri!.AbsolutePath;
            Requests.Add($"{r.Method} {path}");
            if (path == "/api/login/Basic")
            {
                LoginBody = await r.Content!.ReadAsStringAsync(ct);
                var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
                if (LoginSetsCookie) resp.Headers.Add("Set-Cookie", "AuthCookie=abc; Path=/");
                return resp;
            }
            if (path == "/api/meters/aggregates")
            {
                var code = AggregateCodes.Count > 0 ? AggregateCodes.Dequeue() : HttpStatusCode.OK;
                return new HttpResponseMessage(code) { Content = new StringContent("""{"load":{"instant_power":1}}""") };
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"percentage":50}""") };
        }
    }

    private static PowerwallOptions Options() => new()
    {
        Url = "https://gw/api/meters/aggregates", LoginUrl = "https://gw/api/login/Basic", LoginPassword = "pw\"x",
        SocUrl = "https://gw/api/system_status/soe", SocParameter = "v11",
    };

    [Fact]
    public async Task Logs_in_once_then_reads_aggregates_and_soc()
    {
        var gw = new Gateway();
        using var c = new PowerwallClient(Options(), NullLogger.Instance, gw);
        var (agg, soe) = await c.FetchAsync(default);
        await c.FetchAsync(default);

        Assert.Contains("instant_power", agg);
        Assert.Contains("percentage", soe);
        Assert.Equal(1, gw.Requests.Count(r => r.EndsWith("/api/login/Basic")));
        // Proper JSON encoding (the Java build concatenated strings, so a quote in the password broke login).
        var login = JsonDocument.Parse(gw.LoginBody!).RootElement;
        Assert.Equal("customer", login.GetProperty("username").GetString());
        Assert.Equal("pw\"x", login.GetProperty("password").GetString());
        Assert.False(login.GetProperty("force_sm_off").GetBoolean());
        Assert.False(login.TryGetProperty("email", out _));
    }

    [Fact]
    public async Task Expired_session_logs_in_again_on_next_poll()
    {
        var gw = new Gateway();
        gw.AggregateCodes.Enqueue(HttpStatusCode.OK);
        gw.AggregateCodes.Enqueue(HttpStatusCode.Unauthorized);
        using var c = new PowerwallClient(Options(), NullLogger.Instance, gw);

        await c.FetchAsync(default);
        await Assert.ThrowsAsync<HttpRequestException>(() => c.FetchAsync(default));
        await c.FetchAsync(default);

        Assert.Equal(2, gw.Requests.Count(r => r.EndsWith("/api/login/Basic")));
    }

    [Fact]
    public async Task Failed_login_throws_with_hint()
    {
        using var c = new PowerwallClient(Options(), NullLogger.Instance, new Gateway { LoginSetsCookie = false });
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => c.FetchAsync(default));
        Assert.Contains("LoginPassword", e.Message);
    }

    [Fact]
    public async Task No_login_url_skips_authentication()
    {
        var gw = new Gateway();
        var o = Options();
        o.LoginUrl = null;
        o.SocUrl = null;
        using var c = new PowerwallClient(o, NullLogger.Instance, gw);
        var (_, soe) = await c.FetchAsync(default);
        Assert.Null(soe);
        Assert.Equal(["GET /api/meters/aggregates"], gw.Requests);
    }

    [Theory]
    [InlineData(true, null, SslPolicyErrors.RemoteCertificateNameMismatch, true)]
    [InlineData(false, null, SslPolicyErrors.RemoteCertificateChainErrors, false)]
    [InlineData(false, null, SslPolicyErrors.None, true)]
    [InlineData(true, "AB:CD", SslPolicyErrors.RemoteCertificateChainErrors, false)] // pinned, cert doesn't match
    public void Certificate_policy(bool allowSelfSigned, string? thumb, SslPolicyErrors errors, bool ok) =>
        Assert.Equal(ok, PowerwallClient.ValidateCertificate(new PowerwallOptions { AllowSelfSignedCertificate = allowSelfSigned, CertificateThumbprint = thumb }, null, errors));
}

public class ConfigTests
{
    [Fact]
    public void Imports_java_ini_files()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "pvoutput.ini"), """
            # comment
            key=abc123
            sid=2610
            dir=D:/Applications/PVOutput
            format=powerwall
            endtime=23:55
            direction=in
            service-dryrun=false
            service-url=http://pvoutput.org
            max-retries-soft=30
            max-retries-hard=40
            upload-temperature=true
            upload-voltage=true
            """);
        File.WriteAllText(Path.Combine(dir.Path, "powerwall.ini"), """
            #url=https://192.168.91.1/api/meters/aggregates
            url=https://192.168.91.1/api/meters/aggregates
            login-url=https://192.168.91.1/api/login/Basic
            login-pass=secret
            poll=300
            direction=in
            # power=instant_power
            voltage=instant_average_voltage
            soc-url=https://192.168.91.1/api/system_status/soe
            soc-parameter=v11
            v7=battery.instant_power
            v8=load.instant_power
            v9=solar.energy_exported
            v10=site.instant_power
            v12=solar.instant_power
            # rule=
            """);

        var notes = new List<string>();
        var o = IniImporter.Import(dir.Path, notes);

        Assert.Equal("abc123", o.PvOutput.ApiKey);
        Assert.Equal(2610, o.PvOutput.SystemId);
        Assert.Equal(@"D:\Applications\PVOutput", o.LogDirectory);
        Assert.Equal("https://pvoutput.org", o.PvOutput.ServiceUrl);
        Assert.Contains(notes, n => n.Contains("upgraded"));
        Assert.Equal("https://192.168.91.1/api/meters/aggregates", o.Powerwall.Url);
        Assert.Equal("secret", o.Powerwall.LoginPassword);
        Assert.Equal("customer", o.Powerwall.LoginUser);
        Assert.Equal("instant_power", o.Powerwall.PowerField);
        Assert.Equal("v11", o.Powerwall.SocParameter);
        Assert.Equal(5, o.Powerwall.Extended.Count);
        Assert.Equal("battery.instant_power", o.Powerwall.Extended["v7"]);
        Assert.Empty(o.Validate());
    }

    [Fact]
    public void Non_powerwall_format_and_rules_produce_notes()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "pvoutput.ini"), "format=aurora\nkey=k\nsid=1");
        File.WriteAllText(Path.Combine(dir.Path, "powerwall.ini"), "url=https://gw/api/meters/aggregates\nrule=v5 = v5 / 3;");
        var notes = new List<string>();
        IniImporter.Import(dir.Path, notes);
        Assert.Contains(notes, n => n.Contains("aurora"));
        Assert.Contains(notes, n => n.Contains("rule"));
    }

    [Fact]
    public void Validation_reports_every_problem()
    {
        var o = new ServiceOptions
        {
            PvOutput = { ApiKey = "", SystemId = 0, StatusIntervalMinutes = 7, EndTime = "25:99", BatchSize = 0 },
            Powerwall = { Url = "not a url", PollSeconds = 1, SocParameter = "v13", Extended = { ["v6"] = "battery" } },
            TimeZone = "Mars/Olympus",
        };
        var errors = o.Validate().ToList();
        Assert.Equal(11, errors.Count);
    }

    [Fact]
    public void Dry_run_does_not_need_credentials()
    {
        var o = new ServiceOptions { PvOutput = { DryRun = true } };
        Assert.Empty(o.Validate());
    }

    [Fact]
    public void Sample_config_binds_and_validates()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "pvoutput.sample.json");
        var o = JsonSerializer.Deserialize<ServiceOptions>(File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })!;
        Assert.Empty(o.Validate());
        Assert.Equal(5, o.Powerwall.Extended.Count);
    }

    [Theory]
    [InlineData("v7", 7)]
    [InlineData("V12", 12)]
    [InlineData("v6", null)]
    [InlineData("v13", null)]
    [InlineData("x", null)]
    [InlineData(null, null)]
    public void Extended_slot_parsing(string? s, int? expected) => Assert.Equal(expected, ExtendedSlot.Parse(s));
}
