using MarketIntel.Aggregation.Pipeline;
using MarketIntel.Aggregation.Storage;
using MarketIntel.Contracts;
using MarketIntel.Domain;
using MarketIntel.TestKit;
using static MarketIntel.TestKit.Ticks;

namespace MarketIntel.Aggregation.Tests;

/// <summary>In-memory store with the same idempotent-upsert semantics as TimescaleDB.</summary>
internal sealed class InMemoryCandleStore : ICandleStore
{
    public Dictionary<(string Symbol, DateTimeOffset Bucket), Candle> Candles { get; } = [];
    public Dictionary<(string, int), DateTimeOffset> Checkpoints { get; } = [];
    public int Commits { get; private set; }

    public void Commit(IReadOnlyList<Candle> candles, IReadOnlyList<PartitionCheckpoint> checkpoints)
    {
        foreach (var c in candles)
        {
            Candles[(c.Symbol.Value, c.BucketStart)] = c; // ON CONFLICT DO UPDATE
        }

        foreach (var cp in checkpoints)
        {
            var key = (cp.Topic, cp.Partition);
            Checkpoints[key] = Checkpoints.TryGetValue(key, out var existing) && existing > cp.ClosedThrough ? existing : cp.ClosedThrough;
        }

        Commits++;
    }

    public DateTimeOffset? LoadCheckpoint(string topic, int partition) =>
        Checkpoints.TryGetValue((topic, partition), out var v) ? v : null;
}

public class AggregationEngineTests
{
    private static readonly PartitionId P0 = new(Topics.Trades, 0);

    private static AggregationEngine NewEngine(ICandleStore store, TimeProvider time) =>
        new(store, new CandleAggregatorOptions { AllowedLateness = TimeSpan.FromSeconds(2), IdleTimeout = TimeSpan.FromSeconds(5) }, time);

    private static byte[] Encode(Tick t) => WireSerializer.Serialize(TradeMessage.From(t));

    /// <summary>A realistic, slightly out-of-order stream across 3 symbols and ~5 minutes.</summary>
    private static List<Tick> Stream()
    {
        var rng = new Random(1234);
        var list = new List<Tick>();
        var price = new Dictionary<string, decimal> { ["AAPL"] = 190m, ["MSFT"] = 410m, ["NVDA"] = 120m };
        for (var i = 0; i < 1500; i++)
        {
            var sym = price.Keys.ElementAt(rng.Next(3));
            price[sym] = Math.Round(price[sym] * (1 + (decimal)((rng.NextDouble() - 0.5) * 0.001)), 2);
            var jitter = rng.NextDouble() < 0.1 ? -rng.NextDouble() * 1.5 : 0; // 10% arrive up to 1.5s late
            list.Add(At(sym, (i * 0.2) + jitter, price[sym], rng.Next(1, 300), i));
        }

        return list;
    }

    private static void Run(AggregationEngine engine, InMemoryCandleStore store, IReadOnlyList<Tick> ticks, int fromOffset, int toOffsetExclusive, out long committed)
    {
        committed = fromOffset;
        for (var offset = fromOffset; offset < toOffsetExclusive; offset++)
        {
            engine.Handle(P0, offset, Encode(ticks[offset]));
            if (offset % 25 == 0)
            {
                var flush = engine.Flush();
                engine.Commit(flush);
                foreach (var (_, next) in flush.Offsets)
                {
                    committed = next;
                }
            }
        }
    }

    [Fact]
    public void Crash_and_replay_produces_exactly_the_same_candles_as_an_uninterrupted_run()
    {
        var ticks = Stream();
        var time = new ManualTimeProvider(T0.AddHours(1));

        // Baseline: one uninterrupted run.
        var baselineStore = new InMemoryCandleStore();
        var baseline = NewEngine(baselineStore, time);
        baseline.Assign(P0);
        Run(baseline, baselineStore, ticks, 0, ticks.Count, out _);

        // Faulty run: crash at an arbitrary point (in-memory state lost), restart from committed offset.
        var store = new InMemoryCandleStore();
        var first = NewEngine(store, time);
        first.Assign(P0);
        Run(first, store, ticks, 0, 737, out var committed);

        var second = NewEngine(store, time); // fresh process
        second.Assign(P0);                    // restores checkpoint from the store
        Run(second, store, ticks, (int)committed, ticks.Count, out _);

        Assert.True(baselineStore.Candles.Count > 10);
        Assert.Equal(baselineStore.Candles.Keys.Order(), store.Candles.Keys.Order());
        foreach (var (key, expected) in baselineStore.Candles)
        {
            Assert.Equal(expected, store.Candles[key]);
        }
    }

    [Fact]
    public void Rebalance_hands_over_without_emitting_partial_windows()
    {
        var store = new InMemoryCandleStore();
        var time = new ManualTimeProvider(T0.AddHours(1));
        var engine = NewEngine(store, time);
        engine.Assign(P0);
        engine.Handle(P0, 0, Encode(At("AAPL", 10, 100m)));
        engine.Revoke(P0);

        Assert.Equal(0, engine.OpenWindows);
        engine.Commit(engine.Flush());
        Assert.Empty(store.Candles);
    }

    [Fact]
    public void Poison_messages_are_flagged_for_the_dead_letter_topic()
    {
        var engine = NewEngine(new InMemoryCandleStore(), new ManualTimeProvider(T0.AddHours(1)));
        engine.Assign(P0);
        Assert.Equal(MessageOutcome.Poison, engine.Handle(P0, 0, "not json"u8));
        Assert.Equal(MessageOutcome.Poison, engine.Handle(P0, 1, "null"u8));
        Assert.Equal(MessageOutcome.Rejected, engine.Handle(P0, 2, Encode(At("AAPL", 1, 1m) with { Price = -1m })));
    }

    [Fact]
    public void Checkpoints_are_written_only_when_they_advance()
    {
        var store = new InMemoryCandleStore();
        var time = new ManualTimeProvider(T0.AddHours(1));
        var engine = NewEngine(store, time);
        engine.Assign(P0);
        engine.Handle(P0, 0, Encode(At("AAPL", 10, 100m)));
        engine.Handle(P0, 1, Encode(At("AAPL", 70, 100m)));

        var first = engine.Flush();
        Assert.Single(first.Checkpoints);
        engine.Commit(first);

        var second = engine.Flush();
        Assert.Empty(second.Checkpoints);
    }
}
