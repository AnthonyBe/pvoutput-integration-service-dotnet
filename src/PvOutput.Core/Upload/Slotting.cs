namespace PvOutput.Core.Upload;

/// <summary>Maps reading times onto PVOutput status slots and decides when a slot may be sent.</summary>
public sealed class Slotting(int intervalMinutes, int pollSeconds, TimeOnly endTime)
{
    public TimeSpan Interval { get; } = TimeSpan.FromMinutes(intervalMinutes);

    /// <summary>
    /// Nearest slot by whole minutes, seconds ignored — what the Java build did (verified against
    /// ~4,000 of its uploads): with a 5-minute interval minutes :x0-:x2 round down and :x3-:x4 round up,
    /// so 22:29:42 → 22:30, 17:47:30 → 17:45, 10:05:33 → 10:05.
    /// </summary>
    public DateTime SlotFor(DateTime time)
    {
        var minute = new DateTime(time.Year, time.Month, time.Day, time.Hour, time.Minute, 0, time.Kind);
        var interval = (int)Interval.TotalMinutes;
        var r = minute.Minute % interval;
        return r > interval / 2 ? minute.AddMinutes(interval - r) : minute.AddMinutes(-r);
    }

    /// <summary>
    /// A slot is sendable once its time has arrived and no later reading can still land in it.
    /// When polling is at least as slow as the interval only one reading can fall in a slot,
    /// so it goes straight away (Java behaviour); otherwise we wait until the slot's window closes.
    /// </summary>
    public bool IsReady(DateTime slot, DateTime now) =>
        now >= slot && (pollSeconds >= Interval.TotalSeconds || now >= slot + WindowCloses);

    /// <summary>
    /// First moment after a slot when SlotFor maps readings to the next slot (whole-minute rule):
    /// floor(interval / 2) + 1 minutes, e.g. 10:03:00 for the 10:00 slot of a 5-minute interval.
    /// </summary>
    public TimeSpan WindowCloses => TimeSpan.FromMinutes((int)Interval.TotalMinutes / 2 + 1);

    /// <summary>
    /// ini: endtime — nothing after this time of day is uploaded (Java: "Output stop at 1435 minutes").
    /// The 00:00 slot counts as the end of the previous day, so it is never sent either; the Java
    /// build's logs show no 00:00 status on any day.
    /// </summary>
    public bool IsWithinEndTime(DateTime slot) =>
        slot.TimeOfDay != TimeSpan.Zero && TimeOnly.FromDateTime(slot) <= endTime;
}
