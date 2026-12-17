using MarketIntel.Aggregation.Storage;
using MarketIntel.Contracts;
using MarketIntel.Domain;
using MarketIntel.Infrastructure;

namespace MarketIntel.Aggregation.Pipeline;

/// <summary>Kafka-agnostic partition identity, so the engine is unit-testable without a broker.</summary>
public readonly record struct PartitionId(string Topic, int Partition);

/// <summary>What a flush produced: bars to publish/persist, checkpoints to persist, offsets now safe to commit.</summary>
public sealed record FlushResult(
    IReadOnlyList<Candle> Candles,
    IReadOnlyList<PartitionCheckpoint> Checkpoints,
    IReadOnlyList<(PartitionId Partition, long NextOffset)> Offsets)
{
    public static readonly FlushResult Empty = new([], [], []);
}

/// <summary>Result of handling one input message.</summary>
public enum MessageOutcome
{
    Accepted,
    Late,
    Rejected,
    /// <summary>Undeserializable: route to the dead-letter topic.</summary>
    Poison,
}

/// <summary>
/// Owns one <see cref="CandleAggregator"/> per assigned partition and implements the
/// assign → restore → aggregate → flush → checkpoint → commit protocol. Single-threaded.
/// </summary>
public sealed class AggregationEngine(ICandleStore store, CandleAggregatorOptions aggregatorOptions, TimeProvider time)
{
    private readonly Dictionary<PartitionId, PartitionState> _partitions = [];

    public int AssignedPartitions => _partitions.Count;

    public int OpenWindows => _partitions.Values.Sum(p => p.Aggregator.OpenWindowCount);

    public void Assign(PartitionId partition)
    {
        var aggregator = new CandleAggregator(aggregatorOptions, time);
        var checkpoint = store.LoadCheckpoint(partition.Topic, partition.Partition);
        if (checkpoint is { } closedThrough)
        {
            aggregator.Restore(closedThrough);
        }

        _partitions[partition] = new PartitionState(aggregator, aggregator.ClosedThrough);
    }

    /// <summary>
    /// Drop state for partitions we no longer own. Nothing is emitted: committed offsets never moved past
    /// an open window, so the new owner rebuilds those windows by replay.
    /// </summary>
    public void Revoke(PartitionId partition)
    {
        if (_partitions.Remove(partition, out var state))
        {
            state.Aggregator.Discard();
        }
    }

    public MessageOutcome Handle(PartitionId partition, long offset, ReadOnlySpan<byte> payload)
    {
        if (!_partitions.TryGetValue(partition, out var state))
        {
            Assign(partition); // defensive: a message can arrive for a partition before our handler ran
            state = _partitions[partition];
        }

        TradeMessage? message;
        try
        {
            message = WireSerializer.DeserializeTrade(payload);
        }
        catch (System.Text.Json.JsonException)
        {
            message = null;
        }

        if (message is null)
        {
            return MessageOutcome.Poison;
        }

        if (!message.TryToTick(out var tick))
        {
            Telemetry.TicksRejected.Add(1);
            return MessageOutcome.Rejected;
        }

        switch (state.Aggregator.Add(tick, offset))
        {
            case TickDisposition.Accepted:
                return MessageOutcome.Accepted;
            case TickDisposition.Late:
                Telemetry.TicksLate.Add(1);
                return MessageOutcome.Late;
            default:
                Telemetry.TicksRejected.Add(1);
                return MessageOutcome.Rejected;
        }
    }

    /// <summary>
    /// Closes due windows across all partitions. The caller must publish + persist the result, and only
    /// then call <see cref="Acknowledge"/> and commit the returned offsets.
    /// </summary>
    public FlushResult Flush()
    {
        List<Candle>? candles = null;
        List<PartitionCheckpoint>? checkpoints = null;
        List<(PartitionId, long)>? offsets = null;

        foreach (var (id, state) in _partitions)
        {
            var closed = state.Aggregator.Flush();
            if (closed.Count > 0)
            {
                (candles ??= []).AddRange(closed);
            }

            if (state.Aggregator.ClosedThrough > state.PersistedClosedThrough)
            {
                (checkpoints ??= []).Add(new PartitionCheckpoint(id.Topic, id.Partition, state.Aggregator.ClosedThrough));
            }

            if (state.Aggregator.CommitPosition is { } next)
            {
                (offsets ??= []).Add((id, next));
            }
        }

        return candles is null && checkpoints is null && offsets is null
            ? FlushResult.Empty
            : new FlushResult(candles ?? [], checkpoints ?? [], offsets ?? []);
    }

    /// <summary>Persists a flush (candles + checkpoints, one transaction) and records it as durable.</summary>
    public void Commit(FlushResult result)
    {
        store.Commit(result.Candles, result.Checkpoints);
        Acknowledge(result);
    }

    /// <summary>Records that a flush's checkpoints are durable.</summary>
    public void Acknowledge(FlushResult result)
    {
        foreach (var cp in result.Checkpoints)
        {
            var id = new PartitionId(cp.Topic, cp.Partition);
            if (_partitions.TryGetValue(id, out var state))
            {
                _partitions[id] = state with { PersistedClosedThrough = cp.ClosedThrough };
            }
        }

        Telemetry.CandlesEmitted.Add(result.Candles.Count);
    }

    private sealed record PartitionState(CandleAggregator Aggregator, DateTimeOffset PersistedClosedThrough);
}
