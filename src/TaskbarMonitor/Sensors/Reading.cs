namespace TaskbarMonitor.Sensors;

/// <summary>
/// One sensor value. <see cref="Tick"/> is Environment.TickCount64 at the moment the value was taken,
/// so the UI can tell fresh, stale and missing readings apart.
/// </summary>
internal readonly record struct Reading(double Value, double Total, long Tick, string? Error)
{
    public static readonly Reading None = new(double.NaN, double.NaN, 0, "no data yet");

    public static Reading Ok(double value, double total = double.NaN) =>
        new(value, total, Environment.TickCount64, null);

    public static Reading Fail(string error) =>
        new(double.NaN, double.NaN, Environment.TickCount64, error);

    public bool HasValue => Error is null && !double.IsNaN(Value);

    public long AgeMs => Tick == 0 ? long.MaxValue : Environment.TickCount64 - Tick;
}

internal enum Freshness { Fresh, Stale, Unavailable }

internal static class ReadingPolicy
{
    /// <summary>Older than this: show the last value, marked as stale.</summary>
    public const long StaleAfterMs = 3_500;

    /// <summary>Older than this: stop showing the value at all.</summary>
    public const long ExpireAfterMs = 15_000;

    public static Freshness Classify(in Reading r)
    {
        if (!r.HasValue) return Freshness.Unavailable;
        long age = r.AgeMs;
        if (age > ExpireAfterMs) return Freshness.Unavailable;
        return age > StaleAfterMs ? Freshness.Stale : Freshness.Fresh;
    }
}

/// <summary>Immutable set of the latest readings. Published by sensor threads, read by the UI thread.</summary>
internal sealed record Snapshot(
    Reading CpuLoad,
    Reading CpuTemp,
    Reading Ram,
    Reading GpuLoad,
    Reading GpuTemp,
    Reading Vram,
    string GpuName,
    string CpuTempSource)
{
    public static readonly Snapshot Empty = new(Reading.None, Reading.None, Reading.None,
        Reading.None, Reading.None, Reading.None, "", "not connected");
}
