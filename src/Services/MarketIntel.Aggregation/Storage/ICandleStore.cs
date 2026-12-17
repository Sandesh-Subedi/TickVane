using MarketIntel.Domain;

namespace MarketIntel.Aggregation.Storage;

/// <summary>Checkpoint of how far a partition's windows have been durably emitted.</summary>
public readonly record struct PartitionCheckpoint(string Topic, int Partition, DateTimeOffset ClosedThrough);

/// <summary>Durable sink for closed candles. Implementations must be idempotent on (symbol, bucket).</summary>
public interface ICandleStore
{
    /// <summary>Atomically upserts candles and advances checkpoints in one transaction.</summary>
    void Commit(IReadOnlyList<Candle> candles, IReadOnlyList<PartitionCheckpoint> checkpoints);

    DateTimeOffset? LoadCheckpoint(string topic, int partition);
}
