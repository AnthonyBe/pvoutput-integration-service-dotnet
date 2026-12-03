using System.Globalization;
using System.Text;
using PvOutput.Core.Config;
using PvOutput.Core.Model;

namespace PvOutput.Core.Upload;

/// <summary>
/// Builds one addbatchstatus entry: date,time,v1,v2,v3,v4,v5,v6,v7,v8,v9,v10,v11,v12
/// Matches the Java build byte-for-byte for consumption (direction In), e.g.
/// <c>20261203,10:05,-1,-1,-1.0,3422,-1000.0,236.4,-70,3422.649,48080189.609,207.01,10.017,3335.81</c>
/// -1 / -1000 are PVOutput's "no value" markers. Unset v7..v12 are sent blank.
/// </summary>
public sealed class StatusFormatter(Direction direction, bool uploadTemperature, bool uploadVoltage)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string Format(Status s)
    {
        var r = s.Reading;
        var sb = new StringBuilder(128);
        sb.Append(s.Slot.ToString("yyyyMMdd,HH:mm", Inv));

        if (direction == Direction.In)
            sb.Append(",-1,-1,").Append(Energy(r.Energy, consumption: true)).Append(',').Append(r.Power.ToString(Inv));
        else
            sb.Append(',').Append(Energy(r.Energy, consumption: false)).Append(',').Append(r.Power.ToString(Inv)).Append(",-1.0,-1");

        sb.Append(',').Append(uploadTemperature ? Model.Format.OneDp(r.Temperature) : "");
        sb.Append(',').Append(uploadVoltage ? Model.Format.OneDp(r.Voltage) : "");

        foreach (var v in r.Extended)
            sb.Append(',').Append(double.IsNaN(v) ? "" : Model.Format.UpToThreeDp(v));

        return sb.ToString();
    }

    // Java printed consumption energy as a double ("-1.0") and unused generation energy as an int ("-1").
    private static string Energy(double e, bool consumption) =>
        e == Reading.NoEnergy ? (consumption ? "-1.0" : "-1") : Model.Format.UpToThreeDp(e);
}
