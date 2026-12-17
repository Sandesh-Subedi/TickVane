using System.Diagnostics;
using Confluent.Kafka;
using MarketIntel.Contracts;
using MarketIntel.Domain;
using MarketIntel.Infrastructure;
using MarketIntel.Infrastructure.Kafka;
using Microsoft.Extensions.Options;

namespace MarketIntel.Aggregation.Pipeline;

/// <summary>
/// Kafka adapter around <see cref="AggregationEngine"/>. Runs on a dedicated thread (librdkafka's
/// Consume is blocking) and performs, in strict order on each flush:
/// <list type="number">
///   <item>publish closed candles to Kafka and wait for acks,</item>
///   <item>upsert candles + checkpoints to TimescaleDB in one transaction,</item>
///   <item>store offsets (committed asynchronously by the client).</item>
/// </list>
/// A crash between any two steps causes replay and idempotent re-writes, never loss or double-counting.
/// </summary>
public sealed partial class AggregationWorker(
    KafkaClientFactory kafka,
    AggregationEngine engine,
    IOptions<AggregationOptions> options,
    TimeProvider time,
    IHostApplicationLifetime lifetime,
    ILogger<AggregationWorker> logger) : BackgroundService
{
    private readonly AggregationOptions _options = options.Value;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Factory.StartNew(() => Run(stoppingToken), stoppingToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run(CancellationToken ct)
    {
        using var producer = kafka.CreateProducer();
        using var consumer = kafka.CreateConsumerBuilder(_options.ConsumerGroup)
            .SetPartitionsAssignedHandler((_, assigned) =>
            {
                foreach (var tp in assigned)
                {
                    engine.Assign(new PartitionId(tp.Topic, tp.Partition.Value));
                }

                LogAssigned(assigned.Count, engine.AssignedPartitions);
            })
            .SetPartitionsRevokedHandler((c, revoked) => OnRevoked(c, revoked.Select(r => r.TopicPartition)))
            .SetPartitionsLostHandler((c, lost) => OnRevoked(c, lost.Select(r => r.TopicPartition), lost: true))
            .Build();

        consumer.Subscribe(Topics.Trades);
        var nextFlush = time.GetTimestamp();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = consumer.Consume(TimeSpan.FromMilliseconds(100));
                if (result is { IsPartitionEOF: false, Message: not null })
                {
                    var pid = new PartitionId(result.Topic, result.Partition.Value);
                    if (engine.Handle(pid, result.Offset.Value, result.Message.Value) == MessageOutcome.Poison)
                    {
                        DeadLetter(producer, result);
                    }
                }

                if (time.GetElapsedTime(nextFlush) >= _options.FlushInterval)
                {
                    FlushAndCommit(producer, consumer);
                    nextFlush = time.GetTimestamp();
                }
            }

            // Graceful shutdown: emit what is due, commit, and let the next owner rebuild open windows.
            FlushAndCommit(producer, consumer);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            // Unknown failure: crash the pod. Kubernetes restarts it and replay restores state exactly.
            LogCrashed(ex);
            Environment.ExitCode = 1;
            lifetime.StopApplication();
        }
        finally
        {
            try
            {
                consumer.Close(); // leaves the group cleanly so partitions rebalance immediately
            }
            catch (KafkaException ex)
            {
                LogCloseFailed(ex.Message);
            }
        }
    }

    private void FlushAndCommit(IProducer<string, byte[]> producer, IConsumer<string, byte[]> consumer)
    {
        var flush = engine.Flush();
        if (ReferenceEquals(flush, FlushResult.Empty))
        {
            return;
        }

        using var activity = Telemetry.ActivitySource.StartActivity("aggregation.flush");
        activity?.SetTag("candles", flush.Candles.Count);

        // 1. Publish downstream. Duplicates are fine (consumers key by symbol+bucket); loss is not.
        foreach (var candle in flush.Candles)
        {
            producer.Produce(Topics.Candles1m, new Message<string, byte[]>
            {
                Key = candle.Symbol.Value,
                Value = WireSerializer.Serialize(CandleMessage.From(candle)),
                Timestamp = new Timestamp(candle.BucketEnd.UtcDateTime),
            });
        }

        if (flush.Candles.Count > 0 && producer.Flush(TimeSpan.FromSeconds(10)) > 0)
        {
            throw new KafkaException(new Error(ErrorCode.Local_TimedOut, "Timed out publishing candles."));
        }

        // 2. Persist candles and checkpoints atomically.
        engine.Commit(flush);

        // 3. Only now is it safe to move the consumer offsets.
        foreach (var (partition, next) in flush.Offsets)
        {
            consumer.StoreOffset(new TopicPartitionOffset(partition.Topic, new Partition(partition.Partition), new Offset(next)));
        }

        var now = time.GetUtcNow();
        foreach (var c in flush.Candles)
        {
            Telemetry.EndToEndLatency.Record((now - c.BucketEnd).TotalMilliseconds, new KeyValuePair<string, object?>("stage", "candle"));
        }
    }

    private void OnRevoked(IConsumer<string, byte[]> consumer, IEnumerable<TopicPartition> partitions, bool lost = false)
    {
        var list = partitions.ToList();
        if (!lost)
        {
            try
            {
                consumer.Commit(); // push already-stored offsets before handing partitions over
            }
            catch (KafkaException ex) when (ex.Error.Code == ErrorCode.Local_NoOffset)
            {
            }
        }

        foreach (var tp in list)
        {
            engine.Revoke(new PartitionId(tp.Topic, tp.Partition.Value));
        }

        LogRevoked(list.Count, lost);
    }

    private void DeadLetter(IProducer<string, byte[]> producer, ConsumeResult<string, byte[]> result)
    {
        Telemetry.DeadLettered.Add(1);
        var headers = result.Message.Headers ?? [];
        headers.Add("dlq-source", System.Text.Encoding.UTF8.GetBytes($"{result.Topic}/{result.Partition.Value}/{result.Offset.Value}"));
        producer.Produce(Topics.DeadLetter, new Message<string, byte[]> { Key = result.Message.Key, Value = result.Message.Value, Headers = headers });
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Assigned {Count} partitions (now own {Total})")]
    private partial void LogAssigned(int count, int total);

    [LoggerMessage(Level = LogLevel.Information, Message = "Revoked {Count} partitions (lost: {Lost})")]
    private partial void LogRevoked(int count, bool lost);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Aggregation loop crashed; exiting for restart")]
    private partial void LogCrashed(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Consumer close failed: {Reason}")]
    private partial void LogCloseFailed(string reason);
}
