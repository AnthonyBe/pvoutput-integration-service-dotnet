using PvOutput.Core.Config;
using PvOutput.Core.Model;
using PvOutput.Core.Storage;
using PvOutput.Core.Upload;

namespace PvOutput.Core.Tests;

/// <summary>
/// Replays reading files written by the Java service and checks we would upload exactly what it did.
/// Fixtures are real lines from PW0-*.log and the matching addbatchstatus requests in pvoutput.log.
/// </summary>
public class ParityTests
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    private static IEnumerable<string> Replay(IEnumerable<Reading> readings)
    {
        var slotting = new Slotting(5, 300, new TimeOnly(23, 55));
        var formatter = new StatusFormatter(Direction.In, uploadTemperature: true, uploadVoltage: true);
        return readings
            .Select(r => new Status(slotting.SlotFor(r.Time), r))
            .Where(s => slotting.IsWithinEndTime(s.Slot))
            .Select(formatter.Format);
    }

    [Fact]
    public void Replayed_readings_match_java_uploads_byte_for_byte()
    {
        var readings = File.ReadLines(Path.Combine(Fixtures, "PW0-sample.log")).Select(ReadingLog.ParseLine).OfType<Reading>().ToList();
        var expected = File.ReadAllLines(Path.Combine(Fixtures, "uploaded-by-java.txt")).ToHashSet();

        var produced = Replay(readings).ToList();

        Assert.Equal(readings.Count - 1, produced.Count); // the 23:59:44 reading rounds to 00:00, never sent
        Assert.All(produced, line => Assert.Contains(line, expected));
    }

    [Fact]
    public void Reading_at_22_29_42_is_sent_as_22_30_slot()
    {
        var r = ReadingLog.ParseLine("20261201;22:29:42;-1000.0;238.4;471;-1.000;-1.000;-10.000;471.163;48050383.008;469.490;17.288;1.200")!;
        Assert.Equal("20261201,22:30,-1,-1,-1.0,471,-1000.0,238.4,-10,471.163,48050383.008,469.49,17.288,1.2", Replay([r]).Single());
    }

    /// <summary>
    /// Full-history check against a copy of the live install, skipped unless PVOUTPUT_PARITY_DIR points at a folder
    /// holding PVOutput/logs/pvoutput.log and PVOutput_Logs/PW0-*.log (not committed: personal data).
    /// </summary>
    [Fact]
    public void Optional_full_log_parity()
    {
        var dir = Environment.GetEnvironmentVariable("PVOUTPUT_PARITY_DIR");
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

        var sentByJava = File.ReadLines(Path.Combine(dir, "PVOutput", "logs", "pvoutput.log"))
            .Where(l => l.Contains("(Controller.java:1806) - >>> "))
            .Select(l => l[(l.IndexOf(">>> ", StringComparison.Ordinal) + 4)..])
            .ToHashSet();
        Assert.NotEmpty(sentByJava);

        var days = sentByJava.Select(l => l[..8]).Distinct();
        var byKey = new Dictionary<string, string>();
        foreach (var day in days)
        {
            var path = Path.Combine(dir, "PVOutput_Logs", $"PW0-{day[..4]}-{day[4..6]}-{day[6..]}.log");
            // A slot can be fed by the previous day's file (23:5x readings) so read both.
            var prev = DateTime.ParseExact(day, "yyyyMMdd", null).AddDays(-1);
            var prevPath = Path.Combine(dir, "PVOutput_Logs", $"PW0-{prev:yyyy-MM-dd}.log");
            var lines = (File.Exists(prevPath) ? File.ReadLines(prevPath) : []).Concat(File.Exists(path) ? File.ReadLines(path) : []);
            foreach (var produced in Replay(lines.Select(ReadingLog.ParseLine).OfType<Reading>()))
                byKey[produced[..14]] = produced;
        }

        // Slots whose source reading isn't in the copied files (e.g. a file truncated by a restart) can't be compared.
        var comparable = sentByJava.Where(j => byKey.ContainsKey(j[..14])).ToList();
        var mismatches = comparable.Where(j => byKey[j[..14]] != j).ToList();
        // Only judge "extra" slots inside the window each Java log actually covers, per day.
        var windows = sentByJava.GroupBy(j => j[..8]).ToDictionary(g => g.Key, g => (Min: g.Min(x => x[..14])!, Max: g.Max(x => x[..14])!));
        var extra = byKey.Keys.Except(sentByJava.Select(j => j[..14]))
            .Where(k => windows.TryGetValue(k[..8], out var w) && string.CompareOrdinal(k, w.Min) > 0 && string.CompareOrdinal(k, w.Max) < 0)
            .ToList();

        Console.WriteLine($"Parity: {comparable.Count} of {sentByJava.Count} Java uploads have source readings; {mismatches.Count} differ; {extra.Count} slots we'd send that Java didn't");
        Assert.True(comparable.Count > 0);
        Assert.True(mismatches.Count == 0, $"{mismatches.Count}/{comparable.Count} differ, e.g. {string.Join(" | ", mismatches.Take(3))}");
        Assert.True(extra.Count == 0, $"Would also send: {string.Join(", ", extra.Take(5))}");
    }
}
