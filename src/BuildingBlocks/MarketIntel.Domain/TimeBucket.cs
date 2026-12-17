namespace MarketIntel.Domain;

/// <summary>Aligns timestamps to fixed, UTC-epoch-aligned windows.</summary>
public static class TimeBucket
{
    /// <summary>Returns the inclusive start of the window containing <paramref name="timestamp"/>.</summary>
    public static DateTimeOffset Floor(DateTimeOffset timestamp, TimeSpan interval)
    {
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), "Interval must be positive.");
        }

        var utcTicks = timestamp.UtcTicks;
        return new DateTimeOffset(utcTicks - (utcTicks % interval.Ticks), TimeSpan.Zero);
    }
}
