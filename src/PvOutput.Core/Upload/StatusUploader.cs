using Microsoft.Extensions.Logging;
using PvOutput.Core.Config;
using PvOutput.Core.Model;
using PvOutput.Core.Storage;

namespace PvOutput.Core.Upload;

/// <summary>
/// The upload half of the Java Controller: holds unsent statuses, sends them in batches,
/// retries failures (soft/hard limits) and records accepted slots in the sent ledger.
/// Thread-safe: readings arrive from the poller, Tick runs on the upload loop.
/// </summary>
public sealed class StatusUploader(
    IPvOutputApi api, SentLog sent, Slotting slotting, StatusFormatter formatter,
    PvOutputOptions options, ILogger logger)
{
    private readonly SortedDictionary<DateTime, Pending> _pending = [];
    private readonly Lock _gate = new();
    private long _tick;

    private sealed class Pending(Status status)
    {
        public Status Status { get; set; } = status;
        public int Errors { get; set; }
    }

    public int PendingCount { get { lock (_gate) return _pending.Count; } }

    /// <summary>Queues a reading for its slot. A later reading in the same slot replaces an earlier unsent one.</summary>
    public bool Enqueue(Reading r)
    {
        var slot = slotting.SlotFor(r.Time);
        if (sent.Contains(slot) || !slotting.IsWithinEndTime(slot)) return false;
        lock (_gate)
        {
            if (_pending.TryGetValue(slot, out var p)) p.Status = new Status(slot, r);
            else _pending[slot] = new Pending(new Status(slot, r));
        }
        return true;
    }

    /// <summary>One upload cycle (the Java service ran one per minute).</summary>
    public async Task TickAsync(DateTime now, CancellationToken ct)
    {
        _tick++;
        List<Pending> batch;
        lock (_gate)
        {
            var oldest = now.AddDays(-options.MaxHistoryDays);
            foreach (var stale in _pending.Keys.Where(k => k < oldest).ToList())
            {
                logger.LogWarning("Dropping {Slot:yyyy-MM-dd HH:mm}: older than {Days} days", stale, options.MaxHistoryDays);
                _pending.Remove(stale);
            }

            batch = _pending.Values
                .Where(p => slotting.IsReady(p.Status.Slot, now))
                // Past the soft limit only retry every 5th cycle, as max-retries-soft did.
                .Where(p => p.Errors < options.MaxRetriesSoft || _tick % 5 == 0)
                .Take(options.BatchSize)
                .ToList();
        }
        if (batch.Count == 0) return;

        var entries = batch.Select(p => formatter.Format(p.Status)).ToList();
        foreach (var e in entries) logger.LogInformation(">>> {Entry}", e);

        if (options.DryRun)
        {
            logger.LogInformation("Dry run: {Count} status(es) not sent", batch.Count);
            Complete(batch.Select(p => p.Status.Slot), markSent: false);
            return;
        }

        var result = await api.AddBatchStatusAsync(entries, ct);
        if (result.Outcome == BatchOutcome.Success)
        {
            logger.LogInformation("<<< {Response}", string.Join(';', result.Accepted.Select(kv => $"{kv.Key:yyyyMMdd,HH:mm},{(kv.Value ? 1 : 0)}")));
            // Accepted (1) and not-added (0, e.g. duplicate) are both final; anything PVOutput didn't mention is retried.
            Complete(result.Accepted.Keys, markSent: true);
            Fail(batch.Where(p => !result.Accepted.ContainsKey(p.Status.Slot)), "missing from response");
            return;
        }

        switch (result.Outcome)
        {
            case BatchOutcome.Unauthorized:
                logger.LogError("PVOutput rejected the API key / system id: {Message}", result.Message); break;
            case BatchOutcome.RateLimited:
                logger.LogWarning("PVOutput rate limit hit, will retry: {Message}", result.Message); return; // not the data's fault
            default:
                logger.LogError("{Outcome}: {Message}", result.Outcome, result.Message); break;
        }
        Fail(batch, result.Outcome.ToString());
    }

    private void Complete(IEnumerable<DateTime> slots, bool markSent)
    {
        lock (_gate)
            foreach (var s in slots)
            {
                _pending.Remove(s);
                if (markSent) sent.MarkSent(s);
            }
    }

    private void Fail(IEnumerable<Pending> items, string reason)
    {
        lock (_gate)
            foreach (var p in items)
            {
                p.Errors++;
                if (p.Errors >= options.MaxRetriesHard)
                {
                    logger.LogError("Giving up on {Slot:yyyy-MM-dd HH:mm} after {Errors} attempts ({Reason})", p.Status.Slot, p.Errors, reason);
                    _pending.Remove(p.Status.Slot);
                }
            }
    }
}
