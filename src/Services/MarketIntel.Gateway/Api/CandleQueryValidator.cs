using MarketIntel.Domain;

namespace MarketIntel.Gateway.Api;

/// <summary>Input validation for history queries. Bounded ranges and limits protect the database from expensive scans.</summary>
public static class CandleQueryValidator
{
    public const int MaxLimit = 5_000;

    /// <summary>Max range for the default (1m) interval; other intervals have their own, see <see cref="CandleInterval"/>.</summary>
    public static readonly TimeSpan MaxRange = CandleInterval.OneMinute.MaxRange;

    /// <summary>Validates a 1-minute query.</summary>
    public static Dictionary<string, string[]>? Validate(
        string symbol, DateTimeOffset? from, DateTimeOffset? to, int? limit, DateTimeOffset now,
        out Symbol parsed, out (DateTimeOffset From, DateTimeOffset To) range) =>
        Validate(symbol, null, from, to, limit, now, out parsed, out _, out range);

    public static Dictionary<string, string[]>? Validate(
        string symbol, string? interval, DateTimeOffset? from, DateTimeOffset? to, int? limit, DateTimeOffset now,
        out Symbol parsed, out CandleInterval parsedInterval, out (DateTimeOffset From, DateTimeOffset To) range)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Symbol.TryParse(symbol, out parsed))
        {
            errors["symbol"] = ["Invalid symbol."];
        }

        if (!CandleInterval.TryParse(interval, out parsedInterval))
        {
            errors["interval"] = [$"'interval' must be one of: {string.Join(", ", CandleInterval.All.Select(i => i.Code))}."];
        }

        var end = to ?? now;
        var start = from ?? end - parsedInterval.DefaultLookback;
        range = (start, end);

        if (start >= end)
        {
            errors["from"] = ["'from' must be earlier than 'to'."];
        }
        else if (end - start > parsedInterval.MaxRange)
        {
            errors["range"] = [$"Range may not exceed {parsedInterval.MaxRange.TotalDays} days for interval {parsedInterval.Code}."];
        }

        if (limit is < 1 or > MaxLimit)
        {
            errors["limit"] = [$"'limit' must be between 1 and {MaxLimit}."];
        }

        return errors.Count == 0 ? null : errors;
    }
}
