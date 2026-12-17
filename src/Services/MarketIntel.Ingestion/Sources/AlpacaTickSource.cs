using System.Buffers;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using MarketIntel.Domain;
using MarketIntel.Infrastructure;
using Microsoft.Extensions.Options;

namespace MarketIntel.Ingestion.Sources;

/// <summary>
/// Alpaca real-time trades over WebSocket. Handles auth, subscription, framing, vendor error codes,
/// and reconnects with capped exponential backoff + full jitter (avoids thundering herds after an outage).
/// </summary>
public sealed partial class AlpacaTickSource(IOptions<AlpacaOptions> options, ILogger<AlpacaTickSource> logger) : ITickSource
{
    private const int MaxFrameBytes = 4 * 1024 * 1024;

    // Alpaca error codes that retrying cannot fix.
    private static readonly HashSet<int> FatalCodes = [401, 402, 403, 405, 409];

    private readonly AlpacaOptions _options = options.Value;
    private readonly AlpacaMessageParser _parser = new(options.Value.ExcludedConditions.ToHashSet(StringComparer.Ordinal));

    public string Name => $"alpaca-{_options.Feed}";

    public async IAsyncEnumerable<Tick> StreamAsync(
        IReadOnlyCollection<Symbol> symbols,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.KeyId) || string.IsNullOrWhiteSpace(_options.SecretKey))
        {
            throw new FatalSourceException("Alpaca credentials are not configured (Alpaca__KeyId / Alpaca__SecretKey).");
        }

        // The socket loop writes into a channel so reconnect logic stays out of the iterator.
        var channel = Channel.CreateBounded<Tick>(new BoundedChannelOptions(50_000)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });

        var pump = Task.Run(() => RunWithReconnectAsync(symbols, channel.Writer, cancellationToken), cancellationToken);

        await foreach (var tick in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return tick;
        }

        await pump.ConfigureAwait(false); // surfaces FatalSourceException
    }

    private async Task RunWithReconnectAsync(IReadOnlyCollection<Symbol> symbols, ChannelWriter<Tick> writer, CancellationToken ct)
    {
        var attempt = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await RunSessionAsync(symbols, writer, () => attempt = 0, ct).ConfigureAwait(false);
                }
                catch (FatalSourceException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is WebSocketException or IOException or JsonException or TimeoutException
                                               || (ex is OperationCanceledException && !ct.IsCancellationRequested))
                {
                    LogDisconnected(ex.GetType().Name, ex.Message);
                }

                if (ct.IsCancellationRequested)
                {
                    break;
                }

                Telemetry.SourceReconnects.Add(1);
                var delay = Backoff(++attempt, _options.MaxBackoff);
                LogReconnecting(attempt, delay.TotalMilliseconds);
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }

            writer.TryComplete();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            writer.TryComplete();
        }
        catch (Exception ex)
        {
            writer.TryComplete(ex);
        }
    }

    private async Task RunSessionAsync(IReadOnlyCollection<Symbol> symbols, ChannelWriter<Tick> writer, Action onHealthy, CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
        using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectCts.CancelAfter(TimeSpan.FromSeconds(10));
            await ws.ConnectAsync(new Uri($"{_options.BaseUrl.TrimEnd('/')}/{_options.Feed}"), connectCts.Token).ConfigureAwait(false);
        }

        // Credentials are sent in-band over TLS; they are never logged.
        await SendJsonAsync(ws, new { action = "auth", key = _options.KeyId, secret = _options.SecretKey }, ct).ConfigureAwait(false);

        var ticks = new List<Tick>(256);
        var controls = new List<AlpacaControl>(4);
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var subscribed = false;
        try
        {
            using var frame = new MemoryStream();
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                frame.SetLength(0);
                WebSocketReceiveResult result;
                do
                {
                    using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    idleCts.CancelAfter(TimeSpan.FromSeconds(60)); // dead-connection detection
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), idleCts.Token).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        throw new WebSocketException($"Server closed: {result.CloseStatus} {result.CloseStatusDescription}");
                    }

                    frame.Write(buffer, 0, result.Count);
                    if (frame.Length > MaxFrameBytes)
                    {
                        throw new WebSocketException("Frame exceeded maximum size."); // defend against memory exhaustion
                    }
                }
                while (!result.EndOfMessage);

                ticks.Clear();
                controls.Clear();
                _parser.Parse(frame.GetBuffer().AsSpan(0, (int)frame.Length), ticks, controls);

                foreach (var c in controls)
                {
                    if (c.Type == "error")
                    {
                        if (c.Code is { } code && FatalCodes.Contains(code))
                        {
                            throw new FatalSourceException($"Alpaca rejected the session: {code} {c.Message}");
                        }

                        throw new WebSocketException($"Alpaca error {c.Code}: {c.Message}");
                    }

                    if (c is { Type: "success", Message: "authenticated" } && !subscribed)
                    {
                        await SendJsonAsync(ws, new { action = "subscribe", trades = symbols.Select(s => s.Value).ToArray() }, ct).ConfigureAwait(false);
                        subscribed = true;
                    }
                    else if (c.Type == "subscription")
                    {
                        LogSubscribed(symbols.Count, Name);
                        onHealthy();
                    }
                }

                foreach (var tick in ticks)
                {
                    await writer.WriteAsync(tick, ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task SendJsonAsync<T>(ClientWebSocket ws, T payload, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
    }

    /// <summary>Full-jitter exponential backoff (AWS Architecture Blog). Exposed for tests.</summary>
    internal static TimeSpan Backoff(int attempt, TimeSpan max)
    {
        var ceiling = Math.Min(max.TotalMilliseconds, 500 * Math.Pow(2, Math.Min(attempt, 16)));
#pragma warning disable CA5394 // Jitter, not security.
        return TimeSpan.FromMilliseconds(Random.Shared.NextDouble() * ceiling);
#pragma warning restore CA5394
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alpaca stream disconnected ({ErrorType}): {Reason}")]
    private partial void LogDisconnected(string errorType, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconnecting to Alpaca (attempt {Attempt}) in {DelayMs:F0} ms")]
    private partial void LogReconnecting(int attempt, double delayMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "Subscribed to {Count} symbols on {Source}")]
    private partial void LogSubscribed(int count, string source);
}
