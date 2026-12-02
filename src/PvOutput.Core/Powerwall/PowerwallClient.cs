using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;
using PvOutput.Core.Config;

namespace PvOutput.Core.Powerwall;

public interface IPowerwallSource
{
    /// <summary>Returns (aggregates JSON, soe JSON or null). Throws on failure.</summary>
    Task<(string Aggregates, string? Soe)> FetchAsync(CancellationToken ct);
}

/// <summary>
/// Talks to the Tesla Backup Gateway local API (firmware 20.49+ needs a login).
/// Login body matches the Java build: {"username":"customer","password":"…","email":"…","force_sm_off":false};
/// success = an AuthCookie cookie. A 401/403 on a read drops the session and logs in again next poll.
/// </summary>
public sealed class PowerwallClient : IPowerwallSource, IDisposable
{
    private readonly PowerwallOptions _o;
    private readonly ILogger _log;
    private readonly HttpClient _http;
    private readonly CookieContainer _cookies = new();
    private bool _authenticated;

    public PowerwallClient(PowerwallOptions options, ILogger logger, HttpMessageHandler? handler = null)
    {
        _o = options;
        _log = logger;
        _http = new HttpClient(handler ?? CreateHandler(options, _cookies)) { Timeout = TimeSpan.FromSeconds(15) };
    }

    internal static HttpMessageHandler CreateHandler(PowerwallOptions o, CookieContainer cookies) => new SocketsHttpHandler
    {
        CookieContainer = cookies,
        UseCookies = true,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = (_, cert, _, errors) => ValidateCertificate(o, cert, errors) },
    };

    /// <summary>The gateway's cert is self-signed and issued to an IP, so normal validation always fails.</summary>
    internal static bool ValidateCertificate(PowerwallOptions o, X509Certificate? cert, SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None) return true;
        if (!string.IsNullOrWhiteSpace(o.CertificateThumbprint))
            return cert is X509Certificate2 c2 && string.Equals(c2.Thumbprint, o.CertificateThumbprint.Replace(" ", "").Replace(":", ""), StringComparison.OrdinalIgnoreCase);
        return o.AllowSelfSignedCertificate;
    }

    public async Task<(string Aggregates, string? Soe)> FetchAsync(CancellationToken ct)
    {
        await LoginAsync(ct);
        var aggregates = await GetAsync(_o.Url, ct);
        string? soe = null;
        if (!string.IsNullOrWhiteSpace(_o.SocUrl) && !string.IsNullOrWhiteSpace(_o.SocParameter))
        {
            try { soe = await GetAsync(_o.SocUrl, ct); }
            catch (HttpRequestException e) { _log.LogWarning("State of charge read failed: {Message}", e.Message); }
        }
        return (aggregates, soe);
    }

    private async Task LoginAsync(CancellationToken ct)
    {
        if (_authenticated) return;
        if (string.IsNullOrWhiteSpace(_o.LoginUrl))
        {
            _log.LogInformation("Skipped gateway authentication, no Powerwall.LoginUrl configured");
            _authenticated = true;
            return;
        }

        var body = new Dictionary<string, object?>
        {
            ["username"] = string.IsNullOrEmpty(_o.LoginUser) ? "customer" : _o.LoginUser,
            ["password"] = _o.LoginPassword ?? "",
        };
        if (!string.IsNullOrEmpty(_o.LoginEmail)) body["email"] = _o.LoginEmail;
        body["force_sm_off"] = false;

        // Buffered StringContent (sends Content-Length) rather than PostAsJsonAsync, which streams chunked.
        using var content = new StringContent(System.Text.Json.JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");
        using var resp = await _http.PostAsync(_o.LoginUrl, content, ct);
        var loginUri = new Uri(_o.LoginUrl);
        var gotCookie = _cookies.GetCookies(loginUri)["AuthCookie"] is not null
            || (resp.Headers.TryGetValues("Set-Cookie", out var sc) && sc.Any(c => c.StartsWith("AuthCookie=", StringComparison.Ordinal)));
        if (resp.IsSuccessStatusCode && gotCookie)
        {
            _log.LogInformation("Successful gateway authentication");
            _authenticated = true;
        }
        else
        {
            // Unlike Java (which carried on unauthenticated), fail the poll so the reason is obvious in the log.
            throw new HttpRequestException($"Failed gateway authentication ({(int)resp.StatusCode}). Check Powerwall.LoginPassword.", null, resp.StatusCode);
        }
    }

    private async Task<string> GetAsync(string url, CancellationToken ct)
    {
        _log.LogDebug(">>> {Url}", url);
        using var resp = await _http.GetAsync(url, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            _authenticated = false; // session expired: log in again next poll
            throw new HttpRequestException($"Gateway returned {(int)resp.StatusCode}, re-authenticating next poll", null, resp.StatusCode);
        }
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"Gateway returned {(int)resp.StatusCode} for {url}", null, resp.StatusCode);
        return body;
    }

    public void Dispose() => _http.Dispose();
}
