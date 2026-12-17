using System.Text.Json;
using System.Text.Json.Serialization;
using MarketIntel.Domain;

namespace MarketIntel.Contracts;

/// <summary>Trade event on <see cref="Topics.Trades"/>. Short property names keep the hot path compact.</summary>
public sealed record TradeMessage(
    [property: JsonPropertyName("s")] string Symbol,
    [property: JsonPropertyName("p")] decimal Price,
    [property: JsonPropertyName("q")] long Size,
    [property: JsonPropertyName("t")] DateTimeOffset Timestamp,
    [property: JsonPropertyName("i")] long TradeId,
    [property: JsonPropertyName("x")] string Exchange)
{
    public const int SchemaVersion = 1;

    public static TradeMessage From(Tick t) => new(t.Symbol.Value, t.Price, t.Size, t.Timestamp, t.TradeId, t.Exchange);

    /// <summary>Converts to a domain tick, returning false for anything that fails validation.</summary>
    public bool TryToTick(out Tick tick)
    {
        tick = null!;
        if (!Domain.Symbol.TryParse(Symbol, out var symbol))
        {
            return false;
        }

        tick = new Tick(symbol, Price, Size, Timestamp.ToUniversalTime(), TradeId, Exchange ?? string.Empty);
        return tick.IsValid;
    }
}

/// <summary>Closed candle on <see cref="Topics.Candles1m"/> and the shape pushed to browsers.</summary>
public sealed record CandleMessage(
    [property: JsonPropertyName("s")] string Symbol,
    [property: JsonPropertyName("t")] DateTimeOffset BucketStart,
    [property: JsonPropertyName("iv")] int IntervalSeconds,
    [property: JsonPropertyName("o")] decimal Open,
    [property: JsonPropertyName("h")] decimal High,
    [property: JsonPropertyName("l")] decimal Low,
    [property: JsonPropertyName("c")] decimal Close,
    [property: JsonPropertyName("v")] long Volume,
    [property: JsonPropertyName("n")] int TradeCount,
    [property: JsonPropertyName("vw")] decimal Vwap)
{
    public const int SchemaVersion = 1;

    public static CandleMessage From(Candle c) => new(
        c.Symbol.Value, c.BucketStart, (int)c.Interval.TotalSeconds,
        c.Open, c.High, c.Low, c.Close, c.Volume, c.TradeCount, c.Vwap);
}

/// <summary>AOT/trim-safe, reflection-free serializers for all wire contracts.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    NumberHandling = JsonNumberHandling.Strict)]
[JsonSerializable(typeof(TradeMessage))]
[JsonSerializable(typeof(CandleMessage))]
[JsonSerializable(typeof(CandleMessage[]))]
public sealed partial class ContractsJsonContext : JsonSerializerContext;

/// <summary>Convenience helpers around <see cref="ContractsJsonContext"/>.</summary>
public static class WireSerializer
{
    public static byte[] Serialize(TradeMessage m) => JsonSerializer.SerializeToUtf8Bytes(m, ContractsJsonContext.Default.TradeMessage);

    public static byte[] Serialize(CandleMessage m) => JsonSerializer.SerializeToUtf8Bytes(m, ContractsJsonContext.Default.CandleMessage);

    public static TradeMessage? DeserializeTrade(ReadOnlySpan<byte> utf8) => JsonSerializer.Deserialize(utf8, ContractsJsonContext.Default.TradeMessage);

    public static CandleMessage? DeserializeCandle(ReadOnlySpan<byte> utf8) => JsonSerializer.Deserialize(utf8, ContractsJsonContext.Default.CandleMessage);
}
