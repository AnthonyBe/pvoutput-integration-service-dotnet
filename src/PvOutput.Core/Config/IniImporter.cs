using System.Globalization;

namespace PvOutput.Core.Config;

/// <summary>Converts the Java build's conf/pvoutput.ini + conf/powerwall.ini into ServiceOptions.</summary>
public static class IniImporter
{
    public static ServiceOptions Import(string confDirectory, List<string> notes)
    {
        var main = ReadProperties(Path.Combine(confDirectory, "pvoutput.ini"));
        var o = new ServiceOptions();
        var p = o.PvOutput;

        if (main.TryGetValue("format", out var format) && !format.Equals("powerwall", StringComparison.OrdinalIgnoreCase))
            notes.Add($"pvoutput.ini format is '{format}': only the powerwall reader has been ported.");

        p.ApiKey = Get(main, "key") ?? "";
        p.SystemId = Int(main, "sid") ?? 0;
        if (Get(main, "dir") is { } dir) o.LogDirectory = dir.Replace('/', '\\');
        o.TimeZone = Get(main, "timezone");
        if (Get(main, "endtime") is { } end) p.EndTime = end;
        p.DryRun = Bool(main, "service-dryrun") ?? false;
        if (Get(main, "service-url") is { } url)
        {
            p.ServiceUrl = url.StartsWith("http://pvoutput.org", StringComparison.OrdinalIgnoreCase) ? "https://pvoutput.org" : url;
            if (p.ServiceUrl != url) notes.Add($"service-url {url} upgraded to {p.ServiceUrl} so the API key is encrypted in transit.");
        }
        p.MaxRetriesSoft = Int(main, "max-retries-soft") ?? p.MaxRetriesSoft;
        p.MaxRetriesHard = Int(main, "max-retries-hard") ?? p.MaxRetriesHard;
        p.UploadTemperature = Bool(main, "upload-temperature") ?? p.UploadTemperature;
        p.UploadVoltage = Bool(main, "upload-voltage") ?? p.UploadVoltage;
        if (Int(main, "interval") is int iv) p.StatusIntervalMinutes = iv;

        var pwPath = Path.Combine(confDirectory, "powerwall.ini");
        if (!File.Exists(pwPath)) { notes.Add("powerwall.ini not found; Powerwall section left at defaults."); return o; }
        var pw = ReadProperties(pwPath);
        var w = o.Powerwall;

        if (Get(pw, "url") is { } pwUrl)
        {
            var urls = pwUrl.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            w.Url = urls[0];
            if (urls.Length > 1) notes.Add("powerwall.ini lists several urls; only the first is used.");
        }
        w.LoginUrl = Get(pw, "login-url");
        w.LoginUser = Get(pw, "login-user") ?? w.LoginUser;
        w.LoginPassword = Get(pw, "login-pass");
        w.LoginEmail = Get(pw, "login-email");
        w.PollSeconds = Int(pw, "poll") ?? w.PollSeconds;
        var direction = Get(pw, "direction") ?? Get(main, "direction");
        if (direction is not null)
            w.Direction = direction.Equals("out", StringComparison.OrdinalIgnoreCase) ? Direction.Out : Direction.In;
        w.PowerField = Get(pw, "power") ?? w.PowerField;
        w.VoltageField = Get(pw, "voltage");
        w.SocUrl = Get(pw, "soc-url");
        w.SocParameter = Get(pw, "soc-parameter");
        for (var i = 7; i <= 12; i++)
            if (Get(pw, $"v{i}") is { } map) w.Extended[$"v{i}"] = map;
        if (Get(pw, "rule") is not null)
            notes.Add("powerwall.ini has a 'rule' (BeanShell script); rules are not supported and it was ignored.");
        if (w.SocParameter is { } soc && w.Extended.ContainsKey(soc))
            notes.Add($"{soc} is mapped to both '{w.Extended[soc]}' and state of charge; state of charge wins (same as Java).");

        return o;
    }

    /// <summary>Minimal java.util.Properties reader: '#'/'!' comments, '=' or ':' separators, trimmed values.</summary>
    public static Dictionary<string, string> ReadProperties(string path)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or '!') continue;
            var i = line.IndexOfAny(['=', ':']);
            if (i <= 0) continue;
            d[line[..i].Trim()] = line[(i + 1)..].Trim();
        }
        return d;
    }

    private static string? Get(Dictionary<string, string> d, string k) => d.TryGetValue(k, out var v) && v.Length > 0 ? v : null;
    private static int? Int(Dictionary<string, string> d, string k) => Get(d, k) is { } v && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
    private static bool? Bool(Dictionary<string, string> d, string k) => Get(d, k) is { } v && bool.TryParse(v, out var b) ? b : null;
}
