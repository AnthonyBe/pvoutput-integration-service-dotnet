using System.Globalization;
using System.Text.Json.Nodes;
using PvOutput.Core.Config;
using PvOutput.Core.Model;

namespace PvOutput.Core.Powerwall;

/// <summary>
/// Turns /api/meters/aggregates (+ optional /api/system_status/soe) JSON into a Reading.
/// Ported from PowerwallLogReader$PowerwallFileWriter (v1.5.5.x, recovered from bytecode):
///  - direction In reads the "load" meter, Out reads the "solar" meter
///  - power = (int) meter[power field]  (Java intValue(): truncates toward zero)
///  - voltage = meter[voltage field] when configured
///  - v7..v12 = aggregates[meter][field] for each "meter.field" mapping
///  - state of charge "percentage" goes to soc-parameter, applied after v7..v12 so it wins
///  - time = meter.last_communication_time
/// </summary>
public sealed class PowerwallParser(PowerwallOptions options, TimeZoneInfo zone)
{
    public string MeterName => options.Direction == Direction.In ? "load" : "solar";

    /// <summary>Returns null when the payload has no usable meter/power (the Java build skipped those polls too).</summary>
    public Reading? Parse(string aggregatesJson, string? soeJson, DateTimeOffset now, Action<string>? warn = null)
    {
        if (JsonNode.Parse(aggregatesJson) is not JsonObject root) { warn?.Invoke("Aggregates payload is not a JSON object"); return null; }
        if (root[MeterName] is not JsonObject meter) { warn?.Invoke($"Aggregates payload has no '{MeterName}' meter"); return null; }

        var powerField = string.IsNullOrWhiteSpace(options.PowerField) ? "instant_power" : options.PowerField;
        if (Number(meter[powerField]) is not double power) { warn?.Invoke($"'{MeterName}.{powerField}' is missing or not a number"); return null; }

        var time = ParseTime(meter["last_communication_time"], now, warn);

        var reading = new Reading { Time = time, Power = (int)Math.Truncate(power) };

        if (!string.IsNullOrWhiteSpace(options.VoltageField) && Number(meter[options.VoltageField]) is double v)
            reading = reading with { Voltage = v };

        foreach (var (slotName, path) in options.Extended)
        {
            if (ExtendedSlot.Parse(slotName) is not int slot) continue;
            var parts = path.Split('.', 2);
            if (parts.Length == 2 && root[parts[0]] is JsonObject section && Number(section[parts[1]]) is double x)
                reading = reading.WithExtended(slot, x);
        }

        if (soeJson is not null && ExtendedSlot.Parse(options.SocParameter) is int socSlot)
        {
            if (JsonNode.Parse(soeJson) is JsonObject soe && Number(soe["percentage"]) is double pct)
                reading = reading.WithExtended(socSlot, pct);
            else
                warn?.Invoke("State of charge payload has no numeric 'percentage'");
        }

        return reading;
    }

    private DateTime ParseTime(JsonNode? node, DateTimeOffset now, Action<string>? warn)
    {
        if (node?.GetValueKind() == System.Text.Json.JsonValueKind.String
            && DateTimeOffset.TryParse(node.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t))
        {
            return TimeZoneInfo.ConvertTime(t, zone).DateTime;
        }
        warn?.Invoke($"Invalid or missing last_communication_time '{node}', using current time");
        return TimeZoneInfo.ConvertTime(now, zone).DateTime;
    }

    private static double? Number(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number && v.TryGetValue<double>(out var d) && !double.IsNaN(d) ? d : null;
}
