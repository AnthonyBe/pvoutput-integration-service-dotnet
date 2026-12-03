using System.Globalization;

namespace PvOutput.Core.Storage;

/// <summary>
/// Ledger of slots PVOutput has accepted, same format as the Java build's logs/status.log
/// ("yyyyMMddHHmmss,0,1"), so the Java file can be copied over to avoid re-uploading history.
/// </summary>
public sealed class SentLog
{
    private readonly string _path;
    private readonly HashSet<DateTime> _sent = [];
    private readonly Lock _gate = new();

    public SentLog(string path, DateTime keepSince)
    {
        _path = path;
        if (!File.Exists(path)) return;

        var kept = new List<string>();
        foreach (var line in File.ReadLines(path))
        {
            var f = line.Split(',');
            if (f.Length >= 1 && DateTime.TryParseExact(f[0], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
                && t >= keepSince && _sent.Add(t))
                kept.Add(line);
        }
        // Prune old entries so the file doesn't grow forever (the Java file reached 4,600+ lines).
        // Write a temp file beside it and swap it in, so a crash mid-write can't lose the ledger.
        var temp = path + ".tmp";
        File.WriteAllLines(temp, kept);
        File.Move(temp, path, overwrite: true);
    }

    public int Count { get { lock (_gate) return _sent.Count; } }

    public bool Contains(DateTime slot) { lock (_gate) return _sent.Contains(slot); }

    public void MarkSent(DateTime slot)
    {
        lock (_gate)
        {
            if (_sent.Contains(slot)) return;
            // Persist first: if the write fails the slot isn't marked, so the next MarkSent retries it.
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            File.AppendAllText(_path, slot.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ",0,1" + Environment.NewLine);
            _sent.Add(slot);
        }
    }
}
