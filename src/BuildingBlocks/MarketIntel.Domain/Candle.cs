namespace MarketIntel.Domain;

/// <summary>An immutable, closed OHLCV bar.</summary>
public sealed record Candle(
    Symbol Symbol,
    DateTimeOffset BucketStart,
    TimeSpan Interval,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    long Volume,
    int TradeCount,
    decimal Vwap)
{
    public DateTimeOffset BucketEnd => BucketStart + Interval;
}
