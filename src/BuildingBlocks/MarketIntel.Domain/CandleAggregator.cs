namespace MarketIntel.Domain;

/// <summary>Tuning for <see cref="CandleAggregator"/>.</summary>
public sealed record CandleAggregatorOptions
{
    /// <summary>Window size. Default 1 minute.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>How long after a window's end we still accept out-of-order ticks for it.</summary>
    public TimeSpan AllowedLateness { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// If no tick arrives for this long, event time is extrapolated at wall-clock rate so quiet
    /// symbols still close their windows. Never triggers during replay because data arrives continuously.
    /// </summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Ticks stamped further than this into the future are rejected (bad vendor clocks).</summary>
    public TimeSpan MaxFutureSkew { get; init; } = TimeSpan.FromSeconds(30);

    public void Validate()
    {
        if (Interval <= TimeSpan.Zero || AllowedLateness < TimeSpan.Zero || IdleTimeout <= TimeSpan.Zero || MaxFutureSkew < TimeSpan.Zero)
        {
            throw new ArgumentException("Invalid CandleAggregatorOptions.");
        }
    }
}

/// <summary>Outcome of offering a tick to the aggregator.</summary>
public enum TickDisposition
{
    Accepted,
    /// <summary>Its window was already emitted (or covered by a restored checkpoint).</summary>
    Late,
    /// <summary>Failed validation (non-positive price/size, non-UTC, or too far in the future).</summary>
    Rejected,
}

/// <summary>
/// Event-time tumbling-window OHLCV aggregator for one ordered input stream (one Kafka partition).
///
/// <para><b>Correctness model.</b> Windows close when the watermark (max event time seen, minus
/// <see cref="CandleAggregatorOptions.AllowedLateness"/>) passes their end. <see cref="ClosedThrough"/> is
/// checkpointed atomically with the emitted candles; on restart, <see cref="Restore"/> plus replay from
/// <see cref="CommitPosition"/> rebuilds exactly the windows that were open, and ticks for windows already
/// persisted are dropped as late. Combined with idempotent upserts this gives effectively-once output.</para>
///
/// <para>Not thread-safe by design: one instance per partition, driven by one consumer loop.</para>
/// </summary>
public sealed class CandleAggregator
{
    private readonly CandleAggregatorOptions _options;
    private readonly TimeProvider _time;
    private readonly Dictionary<Symbol, SortedList<DateTimeOffset, CandleAccumulator>> _open = [];

    private DateTimeOffset _maxEventTime = DateTimeOffset.MinValue;
    private long _lastArrivalTimestamp;
    private long _lastPosition = -1;

    public CandleAggregator(CandleAggregatorOptions options, TimeProvider time)
    {
        options.Validate();
        _options = options;
        _time = time;
    }

    /// <summary>Every window ending at or before this instant has been emitted.</summary>
    public DateTimeOffset ClosedThrough { get; private set; } = DateTimeOffset.MinValue;

    public int OpenWindowCount { get; private set; }

    /// <summary>
    /// The position to resume from after a crash: the earliest position still feeding an open window,
    /// or one past the last position seen when nothing is open. Null until any input has been seen.
    /// </summary>
    public long? CommitPosition
    {
        get
        {
            if (_lastPosition < 0)
            {
                return null;
            }

            var min = long.MaxValue;
            foreach (var windows in _open.Values)
            {
                foreach (var acc in windows.Values)
                {
                    min = Math.Min(min, acc.FirstPosition);
                }
            }

            return min == long.MaxValue ? _lastPosition + 1 : min;
        }
    }

    /// <summary>Restores the checkpointed watermark after partition assignment, before any ticks are added.</summary>
    public void Restore(DateTimeOffset closedThrough)
    {
        if (OpenWindowCount != 0)
        {
            throw new InvalidOperationException("Restore must be called before any ticks are added.");
        }

        ClosedThrough = closedThrough;
    }

    public TickDisposition Add(Tick tick, long position)
    {
        if (position > _lastPosition)
        {
            _lastPosition = position;
        }

        if (!tick.IsValid || tick.Timestamp > _time.GetUtcNow() + _options.MaxFutureSkew)
        {
            return TickDisposition.Rejected;
        }

        var bucketStart = TimeBucket.Floor(tick.Timestamp, _options.Interval);
        if (bucketStart + _options.Interval <= ClosedThrough)
        {
            return TickDisposition.Late;
        }

        if (!_open.TryGetValue(tick.Symbol, out var windows))
        {
            windows = [];
            _open[tick.Symbol] = windows;
        }

        if (!windows.TryGetValue(bucketStart, out var acc))
        {
            acc = new CandleAccumulator(tick.Symbol, bucketStart, _options.Interval, position);
            windows.Add(bucketStart, acc);
            OpenWindowCount++;
        }

        acc.Add(tick, position);

        if (tick.Timestamp > _maxEventTime)
        {
            _maxEventTime = tick.Timestamp;
        }

        _lastArrivalTimestamp = _time.GetTimestamp();
        return TickDisposition.Accepted;
    }

    /// <summary>Current watermark: event time minus lateness, extrapolated by wall-clock when idle.</summary>
    public DateTimeOffset Watermark
    {
        get
        {
            if (_maxEventTime == DateTimeOffset.MinValue)
            {
                return DateTimeOffset.MinValue;
            }

            var idleFor = _time.GetElapsedTime(_lastArrivalTimestamp) - _options.IdleTimeout;
            var eventTime = idleFor > TimeSpan.Zero ? _maxEventTime + idleFor : _maxEventTime;
            return eventTime - _options.AllowedLateness;
        }
    }

    /// <summary>Emits every window whose end is at or before the watermark, ordered by time then symbol.</summary>
    public IReadOnlyList<Candle> Flush() => CloseWhere(Watermark);

    /// <summary>
    /// Drops all open windows without emitting. Used on partition revocation and shutdown: emitting a
    /// half-finished window would persist a wrong bar, whereas offsets were never committed past
    /// <see cref="CommitPosition"/>, so the next owner replays and rebuilds those windows exactly.
    /// </summary>
    public void Discard()
    {
        _open.Clear();
        OpenWindowCount = 0;
    }

    private List<Candle> CloseWhere(DateTimeOffset threshold)
    {
        var closed = new List<Candle>();
        if (OpenWindowCount == 0)
        {
            AdvanceClosedThrough(threshold);
            return closed;
        }

        List<Symbol>? emptySymbols = null;
        foreach (var (symbol, windows) in _open)
        {
            // SortedList keeps windows in time order, so we can stop at the first one still open.
            while (windows.Count > 0 && windows.Values[0].BucketEnd <= threshold)
            {
                closed.Add(windows.Values[0].ToCandle());
                windows.RemoveAt(0);
                OpenWindowCount--;
            }

            if (windows.Count == 0)
            {
                (emptySymbols ??= []).Add(symbol);
            }
        }

        if (emptySymbols is not null)
        {
            foreach (var s in emptySymbols)
            {
                _open.Remove(s);
            }
        }

        AdvanceClosedThrough(threshold);
        closed.Sort(static (a, b) =>
        {
            var byTime = a.BucketStart.CompareTo(b.BucketStart);
            return byTime != 0 ? byTime : string.CompareOrdinal(a.Symbol.Value, b.Symbol.Value);
        });
        return closed;
    }

    private void AdvanceClosedThrough(DateTimeOffset threshold)
    {
        if (threshold == DateTimeOffset.MinValue)
        {
            return;
        }

        // Align down to a window boundary so the checkpoint is a clean "everything before here is done".
        var aligned = TimeBucket.Floor(threshold, _options.Interval);
        if (aligned > ClosedThrough)
        {
            ClosedThrough = aligned;
        }
    }
}
