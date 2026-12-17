using System.Collections.Concurrent;
using Confluent.Kafka;
using MarketIntel.Contracts;
using MarketIntel.Gateway.Hubs;
using MarketIntel.Infrastructure;
using MarketIntel.Infrastructure.Kafka;
using Microsoft.AspNetCore.SignalR;

namespace MarketIntel.Gateway.Streaming;

/// <summary>
/// Fan-out from Kafka to this instance's WebSocket clients.
///
/// <para><b>Scale-out without a backplane:</b> every gateway replica consumes with its own unique group id,
/// so each replica sees every message and pushes only to its local connections. Adding replicas adds
/// connection capacity linearly with no Redis hop (see docs/adr/0004).</para>
///
/// <para>Trades are coalesced per symbol and pushed on a fixed cadence: a symbol printing 2,000 trades a
/// second does not become 2,000 WebSocket frames per client.</para>
/// </summary>
public sealed partial class MarketFeedConsumer(
    KafkaClientFactory kafka,
    IHubContext<MarketHub, IMarketClient> hub,
    SubscriptionRegistry registry,
    IConfiguration config,
    ILogger<MarketFeedConsumer> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<string, TradeUpdate> _latestTrades = new(StringComparer.Ordinal);
    private readonly TimeSpan _pushInterval = config.GetValue("Gateway:TradePushInterval", TimeSpan.FromMilliseconds(250));

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var consume = Task.Factory.StartNew(() => ConsumeLoop(stoppingToken), stoppingToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var push = PushLoopAsync(stoppingToken);
        return Task.WhenAll(consume, push);
    }

    private void ConsumeLoop(CancellationToken ct)
    {
        // Ephemeral group: live tail only, nothing committed. History comes from the REST API.
        var groupId = $"gateway-{Environment.MachineName}-{Guid.NewGuid():N}";
        using var consumer = kafka.CreateConsumerBuilder(groupId, c =>
        {
            c.AutoOffsetReset = AutoOffsetReset.Latest;
            c.EnableAutoCommit = false;
        }).Build();

        consumer.Subscribe([Topics.Candles1m, Topics.Trades]);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var r = consumer.Consume(ct);
                if (r?.Message?.Key is null || !registry.IsWatched(r.Message.Key))
                {
                    continue;
                }

                try
                {
                    if (r.Topic == Topics.Trades)
                    {
                        if (WireSerializer.DeserializeTrade(r.Message.Value) is { } t)
                        {
                            _latestTrades.AddOrUpdate(t.Symbol, new TradeUpdate(t.Symbol, t.Price, t.Size, t.Timestamp),
                                (_, prev) => prev with { P = t.Price, V = prev.V + t.Size, T = t.Timestamp });
                        }
                    }
                    else if (WireSerializer.DeserializeCandle(r.Message.Value) is { } candle)
                    {
                        // Fire-and-forget is intentional: SignalR buffers per connection and drops slow clients.
                        _ = hub.Clients.Group(candle.Symbol).Candle(candle);
                    }
                }
                catch (System.Text.Json.JsonException)
                {
                    LogBadMessage(r.Topic, r.Offset.Value);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            consumer.Close();
        }
    }

    private async Task PushLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(_pushInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                foreach (var symbol in _latestTrades.Keys)
                {
                    if (_latestTrades.TryRemove(symbol, out var update))
                    {
                        await hub.Clients.Group(symbol).Trades([update]);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping undeserializable message {Topic}@{Offset}")]
    private partial void LogBadMessage(string topic, long offset);
}
