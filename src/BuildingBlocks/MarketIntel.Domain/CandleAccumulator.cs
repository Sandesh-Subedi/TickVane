namespace MarketIntel.Domain;

/// <summary>
/// Mutable, single-threaded running state for one symbol in one window. O(1) memory and O(1) per tick.
/// Open/close are chosen by <b>event time</b>, so ticks that arrive slightly out of order still produce
/// the correct bar. Not thread-safe: each instance is owned by exactly one consumer partition loop.
/// </summary>
public sealed class CandleAccumulator
{
    private DateTimeOffset _openTime = DateTimeOffset.MaxValue;
    private DateTimeOffset _closeTime = DateTimeOffset.MinValue;
    private long _openTradeId = long.MaxValue;
    private long _closeTradeId = long.MinValue;
    private decimal _notional;

    public CandleAccumulator(Symbol symbol, DateTimeOffset bucketStart, TimeSpan interval, long firstPosition)
    {
        Symbol = symbol;
        BucketStart = bucketStart;
        Interval = interval;
        FirstPosition = firstPosition;
    }

    public Symbol Symbol { get; }
    public DateTimeOffset BucketStart { get; }
    public TimeSpan Interval { get; }
    public DateTimeOffset BucketEnd => BucketStart + Interval;

    /// <summary>Lowest source position (e.g. Kafka offset) that contributed. Drives safe offset commits.</summary>
    public long FirstPosition { get; private set; }

    public decimal Open { get; private set; }
    public decimal High { get; private set; } = decimal.MinValue;
    public decimal Low { get; private set; } = decimal.MaxValue;
    public decimal Close { get; private set; }
    public long Volume { get; private set; }
    public int TradeCount { get; private set; }

    public void Add(Tick tick, long position)
    {
        if (tick.Timestamp < BucketStart || tick.Timestamp >= BucketEnd)
        {
            throw new ArgumentOutOfRangeException(nameof(tick), "Tick is outside this accumulator's window.");
        }

        if (position < FirstPosition)
        {
            FirstPosition = position;
        }

        // Ties on timestamp are broken by trade id so results are deterministic on replay.
        if (tick.Timestamp < _openTime || (tick.Timestamp == _openTime && tick.TradeId < _openTradeId))
        {
            _openTime = tick.Timestamp;
            _openTradeId = tick.TradeId;
            Open = tick.Price;
        }

        if (tick.Timestamp > _closeTime || (tick.Timestamp == _closeTime && tick.TradeId > _closeTradeId))
        {
            _closeTime = tick.Timestamp;
            _closeTradeId = tick.TradeId;
            Close = tick.Price;
        }

        if (tick.Price > High)
        {
            High = tick.Price;
        }

        if (tick.Price < Low)
        {
            Low = tick.Price;
        }

        checked
        {
            Volume += tick.Size;
            TradeCount++;
            _notional += tick.Price * tick.Size;
        }
    }

    public Candle ToCandle()
    {
        if (TradeCount == 0)
        {
            throw new InvalidOperationException("Cannot build a candle from an empty accumulator.");
        }

        var vwap = decimal.Round(_notional / Volume, 6, MidpointRounding.ToEven);
        return new Candle(Symbol, BucketStart, Interval, Open, High, Low, Close, Volume, TradeCount, vwap);
    }
}
