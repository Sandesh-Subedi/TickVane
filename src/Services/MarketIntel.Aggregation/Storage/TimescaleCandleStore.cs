using System.Diagnostics;
using MarketIntel.Domain;
using MarketIntel.Infrastructure;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace MarketIntel.Aggregation.Storage;

/// <summary>
/// TimescaleDB writer. One round-trip per flush regardless of batch size (array parameters + unnest),
/// fully parameterized (no SQL string building with data), idempotent via ON CONFLICT.
/// Synchronous on purpose: it is called from the dedicated consumer thread.
/// </summary>
public sealed class TimescaleCandleStore(NpgsqlDataSource dataSource, IOptions<AggregationOptions> options) : ICandleStore
{
    private const string UpsertCandlesSql = """
        INSERT INTO market.candles_1m (symbol, bucket, open, high, low, close, volume, trade_count, vwap)
        SELECT * FROM unnest(@symbol, @bucket, @open, @high, @low, @close, @volume, @trades, @vwap)
        ON CONFLICT (symbol, bucket) DO UPDATE SET
            open = EXCLUDED.open, high = EXCLUDED.high, low = EXCLUDED.low, close = EXCLUDED.close,
            volume = EXCLUDED.volume, trade_count = EXCLUDED.trade_count, vwap = EXCLUDED.vwap,
            updated_at = now();
        """;

    private const string UpsertCheckpointSql = """
        INSERT INTO market.aggregation_checkpoints (consumer_group, topic, partition_id, closed_through)
        SELECT @group, * FROM unnest(@topic, @partition, @closed)
        ON CONFLICT (consumer_group, topic, partition_id) DO UPDATE SET
            closed_through = GREATEST(market.aggregation_checkpoints.closed_through, EXCLUDED.closed_through),
            updated_at = now();
        """;

    private const string LoadCheckpointSql = """
        SELECT closed_through FROM market.aggregation_checkpoints
        WHERE consumer_group = @group AND topic = @topic AND partition_id = @partition;
        """;

    private readonly string _group = options.Value.ConsumerGroup;

    public void Commit(IReadOnlyList<Candle> candles, IReadOnlyList<PartitionCheckpoint> checkpoints)
    {
        if (candles.Count == 0 && checkpoints.Count == 0)
        {
            return;
        }

        var sw = Stopwatch.StartNew();
        using var conn = dataSource.OpenConnection();
        using var tx = conn.BeginTransaction();

        if (candles.Count > 0)
        {
            using var cmd = new NpgsqlCommand(UpsertCandlesSql, conn, tx);
            cmd.Parameters.Add(Array("symbol", NpgsqlDbType.Text, candles.Select(c => c.Symbol.Value)));
            cmd.Parameters.Add(Array("bucket", NpgsqlDbType.TimestampTz, candles.Select(c => c.BucketStart.UtcDateTime)));
            cmd.Parameters.Add(Array("open", NpgsqlDbType.Numeric, candles.Select(c => c.Open)));
            cmd.Parameters.Add(Array("high", NpgsqlDbType.Numeric, candles.Select(c => c.High)));
            cmd.Parameters.Add(Array("low", NpgsqlDbType.Numeric, candles.Select(c => c.Low)));
            cmd.Parameters.Add(Array("close", NpgsqlDbType.Numeric, candles.Select(c => c.Close)));
            cmd.Parameters.Add(Array("volume", NpgsqlDbType.Bigint, candles.Select(c => c.Volume)));
            cmd.Parameters.Add(Array("trades", NpgsqlDbType.Integer, candles.Select(c => c.TradeCount)));
            cmd.Parameters.Add(Array("vwap", NpgsqlDbType.Numeric, candles.Select(c => c.Vwap)));
            cmd.ExecuteNonQuery();
        }

        if (checkpoints.Count > 0)
        {
            using var cmd = new NpgsqlCommand(UpsertCheckpointSql, conn, tx);
            cmd.Parameters.AddWithValue("group", _group);
            cmd.Parameters.Add(Array("topic", NpgsqlDbType.Text, checkpoints.Select(c => c.Topic)));
            cmd.Parameters.Add(Array("partition", NpgsqlDbType.Integer, checkpoints.Select(c => c.Partition)));
            cmd.Parameters.Add(Array("closed", NpgsqlDbType.TimestampTz, checkpoints.Select(c => c.ClosedThrough.UtcDateTime)));
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
        Telemetry.DbWriteDuration.Record(sw.Elapsed.TotalMilliseconds);
    }

    public DateTimeOffset? LoadCheckpoint(string topic, int partition)
    {
        using var cmd = dataSource.CreateCommand(LoadCheckpointSql);
        cmd.Parameters.AddWithValue("group", _group);
        cmd.Parameters.AddWithValue("topic", topic);
        cmd.Parameters.AddWithValue("partition", partition);
        return cmd.ExecuteScalar() is DateTime dt ? new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc)) : null;
    }

    private static NpgsqlParameter Array<T>(string name, NpgsqlDbType type, IEnumerable<T> values) =>
        new(name, NpgsqlDbType.Array | type) { Value = values.ToArray() };
}
