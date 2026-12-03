using System.Globalization;

namespace PvOutput.Core.Model;

/// <summary>
/// Number formats reproduced from the Java build's PW0 log files and addbatchstatus requests,
/// so the new service produces byte-identical output (verified against recorded logs in tests).
/// </summary>
public static class Format
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>One decimal place, e.g. 236.8 / -1000.0 (temperature and voltage).</summary>
    public static string OneDp(double d) => Clean(Math.Round(d, 1, MidpointRounding.ToEven)).ToString("0.0", Inv);

    /// <summary>Three fixed decimals, e.g. -1.000 / 3188.826 (log file energy and v7..v12).</summary>
    public static string ThreeDp(double d) => double.IsNaN(d) ? "NaN" : Clean(d).ToString("0.000", Inv);

    /// <summary>Up to three decimals, trailing zeros dropped, e.g. 0 / -70 / 3335.81 (uploaded v7..v12).</summary>
    public static string UpToThreeDp(double d) =>
        Clean(Math.Round(d, 3, MidpointRounding.ToEven)).ToString("0.###", Inv);

    /// <summary>Strip negative zero so we never print "-0".</summary>
    private static double Clean(double d) => d == 0 ? 0 : d;

    public static bool TryParse(string s, out double d)
    {
        if (s.Equals("NaN", StringComparison.OrdinalIgnoreCase) || s.Length == 0) { d = double.NaN; return true; }
        return double.TryParse(s, NumberStyles.Float, Inv, out d);
    }
}
