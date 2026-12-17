using System.Text;
using Confluent.Kafka;
using MarketIntel.Contracts;
using MarketIntel.Domain;
using MarketIntel.Infrastructure;
using MarketIntel.Infrastructure.Kafka;
using MarketIntel.Ingestion.Sources;
using Microsoft.Extensions.Options;

namespace MarketIntel.Ingestion;

/// <summary>
/// Pulls ticks from the configured source and publishes them to Kafka keyed by symbol.
/// Keying by symbol guarantees per-symbol ordering and lets the aggregator own a symbol per partition.
/// </summary>
public sealed partial class IngestionWorker(
    ITickSource source,
    KafkaClientFactory kafka,
    IOptions<IngestionOptions> options,
    IHostApplicationLifetime lifetime,
    ILogger<IngestionWorker> logger) : BackgroundService
{
    private static readonly byte[] SchemaVersionBytes = Encoding.ASCII.GetBytes(TradeMessage.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
    private static readonly byte[] JsonContentType = Encoding.ASCII.GetBytes("application/json");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var symbols = options.Value.Symbols.Select(Symbol.Parse).Distinct().ToArray();
        var sourceBytes = Encoding.ASCII.GetBytes(source.Name);
        using var producer = kafka.CreateProducer();
        LogStarting(source.Name, symbols.Length);

        try
        {
            await foreach (var tick in source.StreamAsync(symbols, stoppingToken).ConfigureAwait(false))
            {
                var message = new Message<string, byte[]>
                {
                    Key = tick.Symbol.Value,
                    Value = WireSerializer.Serialize(TradeMessage.From(tick)),
                    // Use exchange event time as the Kafka timestamp so replays and lag metrics are meaningful.
                    Timestamp = new Timestamp(tick.Timestamp.UtcDateTime),
                    Headers = new Confluent.Kafka.Headers
                    {
                        { Contracts.Headers.SchemaVersion, SchemaVersionBytes },
                        { Contracts.Headers.ContentType, JsonContentType },
                        { Contracts.Headers.Source, sourceBytes },
                    },
                };

                ProduceWithBackpressure(producer, message, stoppingToken);
                Telemetry.TicksIngested.Add(1, new KeyValuePair<string, object?>("source", source.Name));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // normal shutdown
        }
        catch (FatalSourceException ex)
        {
            LogFatal(ex.Message);
            Environment.ExitCode = 2;
            lifetime.StopApplication(); // let the orchestrator surface the CrashLoop rather than spin silently
        }
        finally
        {
            // Give in-flight batches a bounded window to land before the pod exits.
            producer.Flush(TimeSpan.FromSeconds(10));
        }
    }

    private void ProduceWithBackpressure(IProducer<string, byte[]> producer, Message<string, byte[]> message, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                producer.Produce(Topics.Trades, message, OnDelivery);
                return;
            }
            catch (ProduceException<string, byte[]> ex) when (ex.Error.Code == ErrorCode.Local_QueueFull)
            {
                // librdkafka's local queue is full: brokers are slow. Block briefly instead of dropping data.
                ct.ThrowIfCancellationRequested();
                producer.Poll(TimeSpan.FromMilliseconds(50));
            }
        }
    }

    private void OnDelivery(DeliveryReport<string, byte[]> report)
    {
        if (report.Error.IsError)
        {
            Telemetry.ProduceErrors.Add(1);
            LogDeliveryFailed(report.Key, report.Error.Reason);
        }
        else
        {
            var lag = DateTime.UtcNow - report.Message.Timestamp.UtcDateTime;
            Telemetry.EndToEndLatency.Record(lag.TotalMilliseconds, new KeyValuePair<string, object?>("stage", "ingest"));
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Ingestion starting from {Source} for {Count} symbols")]
    private partial void LogStarting(string source, int count);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Fatal source error, stopping: {Reason}")]
    private partial void LogFatal(string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to deliver trade for {Symbol}: {Reason}")]
    private partial void LogDeliveryFailed(string symbol, string reason);
}
