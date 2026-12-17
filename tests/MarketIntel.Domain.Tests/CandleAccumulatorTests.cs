using MarketIntel.Domain;
using MarketIntel.TestKit;
using static MarketIntel.TestKit.Ticks;

namespace MarketIntel.Domain.Tests;

public class CandleAccumulatorTests
{
    private static CandleAccumulator New() => new(Symbol.Parse("AAPL"), T0, TimeSpan.FromMinutes(1), firstPosition: 10);

    [Fact]
    public void Computes_ohlcv_and_vwap()
    {
        var acc = New();
        acc.Add(At("AAPL", 1, 100m, 10), 10);
        acc.Add(At("AAPL", 2, 105m, 30), 11);
        acc.Add(At("AAPL", 3, 98m, 10), 12);
        acc.Add(At("AAPL", 59.9, 101m, 50), 13);

        var c = acc.ToCandle();
        Assert.Equal((100m, 105m, 98m, 101m, 100L, 4), (c.Open, c.High, c.Low, c.Close, c.Volume, c.TradeCount));
        Assert.Equal(101.8m, c.Vwap); // (1000 + 3150 + 980 + 5050) / 100
    }

    [Fact]
    public void Open_and_close_follow_event_time_not_arrival_order()
    {
        var acc = New();
        acc.Add(At("AAPL", 30, 102m), 10);
        acc.Add(At("AAPL", 5, 100m), 11);  // arrives late but happened first
        acc.Add(At("AAPL", 50, 104m), 12);
        acc.Add(At("AAPL", 40, 103m), 13); // arrives last but is not the close

        var c = acc.ToCandle();
        Assert.Equal(100m, c.Open);
        Assert.Equal(104m, c.Close);
    }

    [Fact]
    public void Ties_on_timestamp_break_by_trade_id_for_deterministic_replay()
    {
        var acc = New();
        acc.Add(At("AAPL", 1, 101m, tradeId: 7), 10);
        acc.Add(At("AAPL", 1, 100m, tradeId: 3), 11);

        var c = acc.ToCandle();
        Assert.Equal(100m, c.Open);
        Assert.Equal(101m, c.Close);
    }

    [Fact]
    public void Tracks_lowest_position_for_safe_commits()
    {
        var acc = New();
        acc.Add(At("AAPL", 1, 100m), 15);
        acc.Add(At("AAPL", 2, 100m), 8);
        Assert.Equal(8, acc.FirstPosition);
    }

    [Fact]
    public void Rejects_ticks_outside_the_window()
    {
        var acc = New();
        Assert.Throws<ArgumentOutOfRangeException>(() => acc.Add(At("AAPL", 60, 1m), 1)); // end is exclusive
        Assert.Throws<ArgumentOutOfRangeException>(() => acc.Add(At("AAPL", -0.001, 1m), 1));
    }

    [Fact]
    public void Empty_accumulator_cannot_produce_a_candle() =>
        Assert.Throws<InvalidOperationException>(() => New().ToCandle());

    [Fact]
    public void Time_bucket_floors_to_epoch_aligned_minutes()
    {
        Assert.Equal(T0, TimeBucket.Floor(T0.AddSeconds(59.999), TimeSpan.FromMinutes(1)));
        Assert.Equal(T0.AddMinutes(1), TimeBucket.Floor(T0.AddMinutes(1), TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeBucket.Floor(T0, TimeSpan.Zero));
    }
}
