using MarketIntel.Domain;

namespace MarketIntel.Gateway.Api;

/// <summary>Input validation for history queries. Bounded ranges and limits protect the database from expensive scans.</summary>
public static class CandleQueryValidator
{
    public const int MaxLimit = 5_000;
    public static readonly TimeSpan MaxRange = TimeSpan.FromDays(31);

    public static Dictionary<string, string[]>? Validate(
        string symbol, DateTimeOffset? from, DateTimeOffset? to, int? limit, DateTimeOffset now,
        out Symbol parsed, out (DateTimeOffset From, DateTimeOffset To) range)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Symbol.TryParse(symbol, out parsed))
        {
            errors["symbol"] = ["Invalid symbol."];
        }

        var end = to ?? now;
        var start = from ?? end.AddDays(-1);
        range = (start, end);

        if (start >= end)
        {
            errors["from"] = ["'from' must be earlier than 'to'."];
        }
        else if (end - start > MaxRange)
        {
            errors["range"] = [$"Range may not exceed {MaxRange.TotalDays} days."];
        }

        if (limit is < 1 or > MaxLimit)
        {
            errors["limit"] = [$"'limit' must be between 1 and {MaxLimit}."];
        }

        return errors.Count == 0 ? null : errors;
    }
}
