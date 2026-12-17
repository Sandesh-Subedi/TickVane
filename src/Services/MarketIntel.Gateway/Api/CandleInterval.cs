namespace MarketIntel.Gateway.Api;

/// <summary>
/// A supported chart timeframe. Each maps to a fixed, whitelisted relation, so the view name in SQL
/// can never come from user input.
/// </summary>
public sealed record CandleInterval(string Code, string Relation, int Seconds, TimeSpan DefaultLookback, TimeSpan MaxRange)
{
    public static readonly CandleInterval OneMinute = new("1m", "market.candles_1m", 60, TimeSpan.FromDays(1), TimeSpan.FromDays(31));
    public static readonly CandleInterval FiveMinutes = new("5m", "market.candles_5m", 300, TimeSpan.FromDays(5), TimeSpan.FromDays(93));
    public static readonly CandleInterval FifteenMinutes = new("15m", "market.candles_15m", 900, TimeSpan.FromDays(15), TimeSpan.FromDays(366));
    public static readonly CandleInterval OneHour = new("1h", "market.candles_1h", 3600, TimeSpan.FromDays(60), TimeSpan.FromDays(731));
    public static readonly CandleInterval OneDay = new("1d", "market.candles_1d", 86400, TimeSpan.FromDays(365 * 5), TimeSpan.FromDays(366 * 20));

    public static readonly IReadOnlyList<CandleInterval> All = [OneMinute, FiveMinutes, FifteenMinutes, OneHour, OneDay];

    public static bool TryParse(string? code, out CandleInterval interval)
    {
        interval = OneMinute;
        if (string.IsNullOrEmpty(code))
        {
            return true; // default
        }

        foreach (var candidate in All)
        {
            if (string.Equals(candidate.Code, code, StringComparison.OrdinalIgnoreCase))
            {
                interval = candidate;
                return true;
            }
        }

        return false;
    }
}
