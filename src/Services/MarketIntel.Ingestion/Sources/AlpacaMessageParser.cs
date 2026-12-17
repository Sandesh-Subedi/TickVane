using System.Globalization;
using System.Text.Json;
using MarketIntel.Domain;

namespace MarketIntel.Ingestion.Sources;

/// <summary>A non-trade control message from the Alpaca stream.</summary>
internal readonly record struct AlpacaControl(string Type, string? Message, int? Code);

/// <summary>
/// Pure parser for Alpaca market-data stream frames (a JSON array of messages). Kept free of I/O so
/// it can be exhaustively unit tested against recorded frames, including malformed vendor input.
/// </summary>
internal sealed class AlpacaMessageParser(IReadOnlySet<string> excludedConditions)
{
    public void Parse(ReadOnlySpan<byte> frame, List<Tick> ticks, List<AlpacaControl> controls)
    {
        using var doc = JsonDocument.Parse(frame.ToArray(), new JsonDocumentOptions { MaxDepth = 8 });
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var msg in doc.RootElement.EnumerateArray())
        {
            if (msg.ValueKind != JsonValueKind.Object || !msg.TryGetProperty("T", out var typeEl))
            {
                continue;
            }

            var type = typeEl.ValueKind == JsonValueKind.String ? typeEl.GetString() : null;
            if (type == "t")
            {
                if (TryParseTrade(msg, out var tick))
                {
                    ticks.Add(tick);
                }
            }
            else if (type is "success" or "error" or "subscription")
            {
                controls.Add(new AlpacaControl(
                    type,
                    Str(msg, "msg"),
                    TryInt64(msg, "code", out var code) && code is >= int.MinValue and <= int.MaxValue ? (int)code : null));
            }
        }
    }

    private bool TryParseTrade(JsonElement msg, out Tick tick)
    {
        tick = null!;
        // Vendor JSON is untrusted: check element kinds before reading, since the typed getters throw on mismatch.
        if (!Symbol.TryParse(Str(msg, "S"), out var symbol)
            || !TryNumber(msg, "p", out decimal price)
            || !TryInt64(msg, "s", out var size)
            || !TryParseTimestamp(Str(msg, "t"), out var ts))
        {
            return false;
        }

        if (msg.TryGetProperty("c", out var conds) && conds.ValueKind == JsonValueKind.Array)
        {
            foreach (var cond in conds.EnumerateArray())
            {
                if (cond.ValueKind == JsonValueKind.String && excludedConditions.Contains(cond.GetString()!))
                {
                    return false;
                }
            }
        }

        var id = TryInt64(msg, "i", out var tid) ? tid : 0L;
        var exchange = Str(msg, "x") ?? string.Empty;
        tick = new Tick(symbol, price, size, ts, id, exchange);
        return tick.IsValid;
    }

    private static string? Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static bool TryNumber(JsonElement obj, string name, out decimal value)
    {
        value = 0;
        return obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out value);
    }

    private static bool TryInt64(JsonElement obj, string name, out long value)
    {
        value = 0;
        return obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out value);
    }

    /// <summary>
    /// Alpaca sends RFC 3339 with up to 9 fractional digits; .NET parses at most 7 (100ns ticks).
    /// Truncate the excess rather than failing every trade.
    /// </summary>
    internal static bool TryParseTimestamp(string? raw, out DateTimeOffset value)
    {
        value = default;
        if (string.IsNullOrEmpty(raw) || raw.Length > 40)
        {
            return false;
        }

        var dot = raw.IndexOf('.', StringComparison.Ordinal);
        if (dot >= 0)
        {
            var end = dot + 1;
            while (end < raw.Length && char.IsAsciiDigit(raw[end]))
            {
                end++;
            }

            if (end - dot - 1 > 7)
            {
                raw = string.Concat(raw.AsSpan(0, dot + 8), raw.AsSpan(end));
            }
        }

        if (!DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value))
        {
            return false;
        }

        value = value.ToUniversalTime();
        return true;
    }
}
