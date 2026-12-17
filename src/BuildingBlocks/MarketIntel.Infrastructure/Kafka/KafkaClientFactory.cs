using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MarketIntel.Infrastructure.Kafka;

/// <summary>
/// Builds Kafka clients with production-safe defaults so no service can accidentally ship with
/// at-most-once or non-idempotent settings.
/// </summary>
public sealed class KafkaClientFactory(IOptions<KafkaOptions> options, ILogger<KafkaClientFactory> logger)
{
    private readonly KafkaOptions _options = options.Value;

    /// <summary>
    /// Idempotent, acks=all producer: no duplicates from retries, no loss on leader failover.
    /// Small linger + LZ4 batches ticks efficiently without adding visible latency.
    /// </summary>
    public IProducer<string, byte[]> CreateProducer(Action<ProducerConfig>? configure = null)
    {
        var config = _options.Apply(new ProducerConfig
        {
            EnableIdempotence = true,
            Acks = Acks.All,
            LingerMs = 5,
            BatchSize = 256 * 1024,
            CompressionType = CompressionType.Lz4,
            MessageTimeoutMs = 30_000,
            SocketKeepaliveEnable = true,
        });
        configure?.Invoke(config);

        return new ProducerBuilder<string, byte[]>(config)
            .SetErrorHandler((_, e) => LogClientError(e))
            .SetLogHandler((_, m) => logger.LogDebug("librdkafka {Facility}: {Message}", m.Facility, m.Message))
            .Build();
    }

    /// <summary>
    /// Consumer with auto offset <i>storing</i> disabled: the application decides when an offset is safe
    /// (after its side effects are durable). Committing stored offsets is still done periodically.
    /// </summary>
    public ConsumerBuilder<string, byte[]> CreateConsumerBuilder(string groupId, Action<ConsumerConfig>? configure = null)
    {
        var config = _options.Apply(new ConsumerConfig
        {
            GroupId = groupId,
            EnableAutoCommit = true,
            AutoCommitIntervalMs = 1_000,
            EnableAutoOffsetStore = false,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            PartitionAssignmentStrategy = PartitionAssignmentStrategy.CooperativeSticky,
            SessionTimeoutMs = 45_000,
            MaxPollIntervalMs = 300_000,
            SocketKeepaliveEnable = true,
        });
        configure?.Invoke(config);

        return new ConsumerBuilder<string, byte[]>(config)
            .SetErrorHandler((_, e) => LogClientError(e))
            .SetLogHandler((_, m) => logger.LogDebug("librdkafka {Facility}: {Message}", m.Facility, m.Message));
    }

    private void LogClientError(Error e)
    {
        if (e.IsFatal)
        {
            logger.LogCritical("Fatal Kafka error {Code}: {Reason}", e.Code, e.Reason);
        }
        else
        {
            logger.LogWarning("Kafka error {Code}: {Reason}", e.Code, e.Reason);
        }
    }
}
