namespace PvOutput.Core.Config;

/// <summary>Root of pvoutput.json. Replaces conf/pvoutput.ini + conf/powerwall.ini.</summary>
public sealed class ServiceOptions
{
    public PvOutputOptions PvOutput { get; set; } = new();
    public PowerwallOptions Powerwall { get; set; } = new();

    /// <summary>Folder for PW0-yyyy-MM-dd.log reading files, status.log and the upload queue (ini: dir).</summary>
    public string LogDirectory { get; set; } = @"D:\Applications\PVOutput";

    /// <summary>Optional IANA or Windows time zone id (ini: timezone). Empty = Windows local time.</summary>
    public string? TimeZone { get; set; }

    public IEnumerable<string> Validate()
    {
        if (string.IsNullOrWhiteSpace(PvOutput.ApiKey) && !PvOutput.DryRun)
            yield return "PvOutput.ApiKey is required (or set PvOutput.DryRun = true).";
        if (PvOutput.SystemId <= 0 && !PvOutput.DryRun)
            yield return "PvOutput.SystemId must be a positive number.";
        if (PvOutput.StatusIntervalMinutes is not (5 or 10 or 15))
            yield return "PvOutput.StatusIntervalMinutes must be 5, 10 or 15.";
        if (PvOutput.BatchSize is < 1 or > 100)
            yield return "PvOutput.BatchSize must be between 1 and 100.";
        if (!TimeOnly.TryParse(PvOutput.EndTime, out _))
            yield return $"PvOutput.EndTime '{PvOutput.EndTime}' is not a valid HH:mm time.";
        if (string.IsNullOrWhiteSpace(LogDirectory))
            yield return "LogDirectory is required.";
        if (!Uri.TryCreate(Powerwall.Url, UriKind.Absolute, out _))
            yield return "Powerwall.Url must be an absolute URL, e.g. https://192.168.91.1/api/meters/aggregates";
        if (Powerwall.PollSeconds < 10)
            yield return "Powerwall.PollSeconds must be at least 10.";
        if (Powerwall.Direction is not (Direction.In or Direction.Out))
            yield return "Powerwall.Direction must be 'In' (consumption/load) or 'Out' (generation/solar).";
        if (Powerwall.SocParameter is { Length: > 0 } p && ExtendedSlot.Parse(p) is null)
            yield return $"Powerwall.SocParameter '{p}' must be one of v7..v12.";
        foreach (var (slot, path) in Powerwall.Extended)
        {
            if (ExtendedSlot.Parse(slot) is null) yield return $"Powerwall.Extended key '{slot}' must be one of v7..v12.";
            if (path.Split('.').Length != 2) yield return $"Powerwall.Extended.{slot} '{path}' must look like 'battery.instant_power'.";
        }
        if (!string.IsNullOrEmpty(TimeZone) && !TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out _))
            yield return $"TimeZone '{TimeZone}' is not a known time zone id.";
    }

    public TimeZoneInfo ResolveTimeZone() =>
        string.IsNullOrEmpty(TimeZone) ? TimeZoneInfo.Local : TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
}

public sealed class PvOutputOptions
{
    public string ApiKey { get; set; } = "";
    public int SystemId { get; set; }

    /// <summary>ini: service-url. The Java build used plain http; HTTPS keeps the API key off the wire.</summary>
    public string ServiceUrl { get; set; } = "https://pvoutput.org";

    /// <summary>ini: service-dryrun. Logs what would be sent without calling PVOutput.</summary>
    public bool DryRun { get; set; }

    public int StatusIntervalMinutes { get; set; } = 5;

    /// <summary>ini: endtime. Statuses after this time of day are not uploaded.</summary>
    public string EndTime { get; set; } = "23:55";

    /// <summary>Statuses per addbatchstatus call. 30 is the free-account limit, 100 with donation.</summary>
    public int BatchSize { get; set; } = 30;

    /// <summary>ini: max-retries-soft. After this many failed attempts a status is retried only every 5th cycle.</summary>
    public int MaxRetriesSoft { get; set; } = 30;

    /// <summary>ini: max-retries-hard. After this many failed attempts a status is dropped.</summary>
    public int MaxRetriesHard { get; set; } = 40;

    /// <summary>Statuses older than this are dropped (PVOutput accepts 14 days, 90 with donation).</summary>
    public int MaxHistoryDays { get; set; } = 14;

    /// <summary>On startup, unsent readings from this many hours back are re-queued from the reading logs.</summary>
    public int CatchUpHours { get; set; } = 24;

    public bool UploadTemperature { get; set; } = true;
    public bool UploadVoltage { get; set; } = true;
}

public enum Direction { In, Out }

public sealed class PowerwallOptions
{
    /// <summary>ini: url — the meters/aggregates endpoint.</summary>
    public string Url { get; set; } = "https://192.168.91.1/api/meters/aggregates";
    public string? LoginUrl { get; set; }
    public string LoginUser { get; set; } = "customer";
    public string? LoginPassword { get; set; }
    public string? LoginEmail { get; set; }

    public int PollSeconds { get; set; } = 300;

    /// <summary>In = consumption (reads the 'load' meter). Out = generation (reads the 'solar' meter).</summary>
    public Direction Direction { get; set; } = Direction.In;

    /// <summary>ini: power — field read from the meter for power (W).</summary>
    public string PowerField { get; set; } = "instant_power";

    /// <summary>ini: voltage — field read from the meter for voltage. Empty = don't read voltage.</summary>
    public string? VoltageField { get; set; }

    /// <summary>ini: soc-url — system_status/soe endpoint for battery state of charge.</summary>
    public string? SocUrl { get; set; }

    /// <summary>ini: soc-parameter — v7..v12 slot for state of charge (%).</summary>
    public string? SocParameter { get; set; }

    /// <summary>ini: v7..v12 = meter.field, e.g. "v7": "battery.instant_power".</summary>
    public Dictionary<string, string> Extended { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The gateway uses a self-signed certificate. When CertificateThumbprint is set only that cert is trusted.</summary>
    public bool AllowSelfSignedCertificate { get; set; } = true;
    public string? CertificateThumbprint { get; set; }

    /// <summary>File name prefix of the reading logs; PW + reader index 0 matches the Java build (PW0-...).</summary>
    public string LogFilePrefix { get; set; } = "PW0";
}

public static class ExtendedSlot
{
    /// <summary>Returns 7..12 for "v7".."v12", otherwise null.</summary>
    public static int? Parse(string? s) =>
        s is { Length: 2 or 3 } && (s[0] is 'v' or 'V') && int.TryParse(s.AsSpan(1), out var n) && n is >= 7 and <= 12 ? n : null;
}
