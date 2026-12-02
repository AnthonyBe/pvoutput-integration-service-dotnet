using PvOutput.Core.Config;
using PvOutput.Core.Powerwall;

namespace PvOutput.Core.Tests;

public class PowerwallParserTests
{
    // Shape of a real /api/meters/aggregates response (trimmed).
    private const string Aggregates = """
    {
      "site":    { "last_communication_time": "2026-12-03T10:05:33.437119+11:00", "instant_power": 207.01, "frequency": 50, "energy_exported": 1.5 },
      "battery": { "last_communication_time": "2026-12-03T10:05:33.437119+11:00", "instant_power": -70 },
      "load":    { "last_communication_time": "2026-12-03T10:05:33.437119+11:00", "instant_power": 3422.649, "instant_average_voltage": 236.4361, "frequency": 50.01 },
      "solar":   { "last_communication_time": "2026-12-03T10:05:33.437119+11:00", "instant_power": 3335.81, "energy_exported": 48080189.609 }
    }
    """;
    private const string Soe = """{ "percentage": 10.0172 }""";

    private static readonly TimeZoneInfo Sydney = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 6, 0, TimeSpan.FromHours(11));

    private static PowerwallOptions LiveOptions() => new()
    {
        Direction = Direction.In,
        VoltageField = "instant_average_voltage",
        SocParameter = "v11",
        Extended = new(StringComparer.OrdinalIgnoreCase)
        {
            ["v7"] = "battery.instant_power", ["v8"] = "load.instant_power", ["v9"] = "solar.energy_exported",
            ["v10"] = "site.instant_power", ["v12"] = "solar.instant_power",
        },
    };

    [Fact]
    public void Parses_live_configuration()
    {
        var r = new PowerwallParser(LiveOptions(), Sydney).Parse(Aggregates, Soe, Now)!;

        Assert.Equal(new DateTime(2026, 12, 3, 10, 5, 33, 437).AddTicks(1190), r.Time);
        Assert.Equal(3422, r.Power);
        Assert.Equal(236.4361, r.Voltage);
        Assert.Equal(-70, r.V(7));
        Assert.Equal(3422.649, r.V(8));
        Assert.Equal(48080189.609, r.V(9));
        Assert.Equal(207.01, r.V(10));
        Assert.Equal(10.0172, r.V(11));
        Assert.Equal(3335.81, r.V(12));
    }

    [Theory]
    [InlineData(3422.999, 3422)]  // Java Double.intValue() truncates, it doesn't round
    [InlineData(-15.9, -15)]      // ... toward zero
    [InlineData(500, 500)]        // integer JSON number (json-simple Long)
    public void Power_truncates_like_java(double raw, int expected)
    {
        var json = $$$"""{"load":{"last_communication_time":"2026-12-03T00:00:00Z","instant_power":{{{raw.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}}}""";
        Assert.Equal(expected, new PowerwallParser(new PowerwallOptions(), Sydney).Parse(json, null, Now)!.Power);
    }

    [Fact]
    public void Out_direction_reads_solar_meter()
    {
        var r = new PowerwallParser(new PowerwallOptions { Direction = Direction.Out }, Sydney).Parse(Aggregates, null, Now)!;
        Assert.Equal(3335, r.Power);
    }

    [Fact]
    public void Utc_timestamp_is_converted_to_configured_zone()
    {
        var json = """{"load":{"last_communication_time":"2026-12-02T23:05:33Z","instant_power":1}}""";
        Assert.Equal(new DateTime(2026, 12, 3, 10, 5, 33), new PowerwallParser(new PowerwallOptions(), Sydney).Parse(json, null, Now)!.Time);
    }

    [Fact]
    public void Missing_or_bad_timestamp_falls_back_to_now()
    {
        var warnings = new List<string>();
        var json = """{"load":{"last_communication_time":"garbage","instant_power":1}}""";
        var r = new PowerwallParser(new PowerwallOptions(), Sydney).Parse(json, null, Now, warnings.Add)!;
        Assert.Equal(new DateTime(2026, 12, 3, 10, 6, 0), r.Time);
        Assert.Single(warnings);
    }

    [Fact]
    public void State_of_charge_overrides_an_extended_mapping_on_the_same_slot()
    {
        var o = LiveOptions();
        o.Extended["v11"] = "load.frequency";
        Assert.Equal(10.0172, new PowerwallParser(o, Sydney).Parse(Aggregates, Soe, Now)!.V(11));
    }

    [Fact]
    public void Unmapped_and_missing_extended_values_stay_unset()
    {
        var o = LiveOptions();
        o.Extended["v9"] = "nosuchmeter.instant_power";
        var r = new PowerwallParser(o, Sydney).Parse(Aggregates, null, Now)!;
        Assert.True(double.IsNaN(r.V(9)));
        Assert.True(double.IsNaN(r.V(11))); // no soe payload
    }

    [Theory]
    [InlineData("""{"site":{}}""")]                                               // no load meter
    [InlineData("""{"load":{"instant_power":"n/a"}}""")]                           // power not a number
    [InlineData("""[]""")]                                                         // not an object
    public void Unusable_payload_returns_null(string json)
    {
        var warnings = new List<string>();
        Assert.Null(new PowerwallParser(new PowerwallOptions(), Sydney).Parse(json, null, Now, warnings.Add));
        Assert.NotEmpty(warnings);
    }

    [Fact]
    public void Bad_soe_payload_warns_but_keeps_reading()
    {
        var warnings = new List<string>();
        var r = new PowerwallParser(LiveOptions(), Sydney).Parse(Aggregates, """{"error":"x"}""", Now, warnings.Add);
        Assert.NotNull(r);
        Assert.Contains(warnings, w => w.Contains("percentage"));
    }
}
