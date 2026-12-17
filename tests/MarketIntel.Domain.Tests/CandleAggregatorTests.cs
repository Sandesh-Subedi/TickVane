using MarketIntel.Domain;
using MarketIntel.TestKit;
using static MarketIntel.TestKit.Ticks;

namespace MarketIntel.Domain.Tests;

public class CandleAggregatorTests
{
    // Wall clock sits ahead of the test ticks so they are never treated as "from the future".
    private readonly ManualTimeProvider _time = new(T0.AddMinutes(10));

    private CandleAggregator New() => new(new CandleAggregatorOptions
    {
        AllowedLateness = TimeSpan.FromSeconds(2),
        IdleTimeout = TimeSpan.FromSeconds(5),
    }, _time);

    [Fact]
    public void Does_not_close_a_window_until_watermark_passes_its_end()
    {
        var agg = New();
        agg.Add(At("AAPL", 10, 100m), 0);
        agg.Add(At("AAPL", 61, 101m), 1); // event time 15:31:01, watermark 15:30:59
        Assert.Empty(agg.Flush());

        agg.Add(At("AAPL", 62, 102m), 2); // watermark 15:31:00 == end of first window
        var closed = Assert.Single(agg.Flush());
        Assert.Equal(T0, closed.BucketStart);
        Assert.Equal(100m, closed.Close);
    }

    [Fact]
    public void Accepts_out_of_order_ticks_within_allowed_lateness()
    {
        var agg = New();
        agg.Add(At("AAPL", 10, 100m), 0);
        agg.Add(At("AAPL", 61, 101m), 1);
        Assert.Equal(TickDisposition.Accepted, agg.Add(At("AAPL", 59, 99m), 2)); // 2s late, still in

        agg.Add(At("AAPL", 63, 101m), 3);
        var c = Assert.Single(agg.Flush());
        Assert.Equal(99m, c.Close);
    }

    [Fact]
    public void Drops_ticks_for_windows_already_emitted()
    {
        var agg = New();
        agg.Add(At("AAPL", 10, 100m), 0);
        agg.Add(At("AAPL", 65, 101m), 1);
        Assert.Single(agg.Flush());

        Assert.Equal(TickDisposition.Late, agg.Add(At("AAPL", 30, 50m), 2));
    }

    [Fact]
    public void Rejects_invalid_and_future_ticks()
    {
        var agg = New();
        Assert.Equal(TickDisposition.Rejected, agg.Add(At("AAPL", 1, 0m), 0));
        Assert.Equal(TickDisposition.Rejected, agg.Add(At("AAPL", 1, 10m, size: 0), 1));
        Assert.Equal(TickDisposition.Rejected, agg.Add(At("AAPL", 3600, 10m), 2)); // an hour in the future
    }

    [Fact]
    public void Idle_symbols_still_close_by_wall_clock_extrapolation()
    {
        var agg = New();
        agg.Add(At("AAPL", 50, 100m), 0);
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Empty(agg.Flush()); // idle 10s - 5s timeout = +5s -> event time 15:30:55, wm 15:30:53

        _time.Advance(TimeSpan.FromSeconds(7)); // idle 17s -> +12s -> 15:31:02, wm 15:31:00
        Assert.Single(agg.Flush());
    }

    [Fact]
    public void Keeps_symbols_independent_and_emits_in_time_then_symbol_order()
    {
        var agg = New();
        agg.Add(At("MSFT", 5, 300m), 0);
        agg.Add(At("AAPL", 6, 100m), 1);
        agg.Add(At("AAPL", 70, 101m), 2);
        agg.Add(At("MSFT", 125, 301m), 3);

        var closed = agg.Flush();
        Assert.Equal(["AAPL@15:30", "MSFT@15:30", "AAPL@15:31"],
            closed.Select(c => $"{c.Symbol}@{c.BucketStart:HH:mm}"));
    }

    [Fact]
    public void Commit_position_never_passes_an_open_window()
    {
        var agg = New();
        Assert.Null(agg.CommitPosition);

        agg.Add(At("AAPL", 10, 100m), 100);
        agg.Add(At("MSFT", 20, 100m), 101);
        Assert.Equal(100, agg.CommitPosition);

        agg.Add(At("AAPL", 65, 100m), 102); // closes 15:30 windows for both symbols
        agg.Flush();
        Assert.Equal(102, agg.CommitPosition); // the 15:31 AAPL window is still open
    }

    [Fact]
    public void Commit_position_is_one_past_last_when_nothing_is_open()
    {
        var agg = New();
        agg.Add(At("AAPL", 10, 100m), 7);
        _time.Advance(TimeSpan.FromMinutes(5));
        agg.Flush();
        Assert.Equal(0, agg.OpenWindowCount);
        Assert.Equal(8, agg.CommitPosition);
    }

    [Fact]
    public void Restored_checkpoint_drops_ticks_for_already_persisted_windows()
    {
        var agg = New();
        agg.Restore(T0.AddMinutes(1));
        Assert.Equal(TickDisposition.Late, agg.Add(At("AAPL", 30, 100m), 0));
        Assert.Equal(TickDisposition.Accepted, agg.Add(At("AAPL", 61, 100m), 1));
        Assert.Throws<InvalidOperationException>(() => agg.Restore(T0));
    }

    [Fact]
    public void Closed_through_is_aligned_to_window_boundaries()
    {
        var agg = New();
        agg.Add(At("AAPL", 10, 100m), 0);
        agg.Add(At("AAPL", 95, 100m), 1); // watermark 15:31:33
        agg.Flush();
        Assert.Equal(T0.AddMinutes(1), agg.ClosedThrough);
    }

    [Fact]
    public void Discard_drops_state_without_emitting()
    {
        var agg = New();
        agg.Add(At("AAPL", 10, 100m), 0);
        agg.Discard();
        Assert.Equal(0, agg.OpenWindowCount);
        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Empty(agg.Flush());
    }

    [Fact]
    public void Volume_overflow_fails_loudly_instead_of_wrapping()
    {
        var agg = New();
        agg.Add(At("AAPL", 1, 1m, size: long.MaxValue), 0);
        Assert.Throws<OverflowException>(() => agg.Add(At("AAPL", 2, 1m, size: 1), 1));
    }
}
