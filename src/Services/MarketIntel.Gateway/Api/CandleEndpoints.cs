using MarketIntel.Domain;
using MarketIntel.Gateway.Data;
using MarketIntel.Gateway.Security;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MarketIntel.Gateway.Api;

public static class CandleEndpoints
{
    public static RouteGroupBuilder MapMarketApi(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup("/api/v1")
            .RequireAuthorization(Policies.MarketDataRead)
            .RequireRateLimiting(RateLimits.PerUser)
            .WithTags("Market data");

        v1.MapGet("/candles/{symbol}", GetCandlesAsync)
            .WithName("GetCandles")
            .CacheOutput(p => p.Expire(TimeSpan.FromSeconds(5)).SetVaryByQuery("interval", "from", "to", "limit"));

        v1.MapGet("/intervals", () => TypedResults.Ok(CandleInterval.All.Select(i => new { code = i.Code, seconds = i.Seconds })))
            .WithName("GetIntervals")
            .CacheOutput(p => p.Expire(TimeSpan.FromHours(1)));

        v1.MapGet("/symbols", (IConfiguration config) =>
            TypedResults.Ok(config.GetSection("Gateway:Symbols").Get<string[]>() ?? []))
            .WithName("GetSymbols")
            .CacheOutput(p => p.Expire(TimeSpan.FromMinutes(5)));

        return v1;
    }

    /// <summary>GET /api/v1/candles/AAPL?interval=5m&amp;from=...&amp;to=...&amp;limit=500</summary>
    internal static async Task<Results<Ok<IReadOnlyList<Contracts.CandleMessage>>, ValidationProblem>> GetCandlesAsync(
        string symbol,
        string? interval,
        DateTimeOffset? from,
        DateTimeOffset? to,
        int? limit,
        ICandleQueries queries,
        TimeProvider time,
        CancellationToken ct)
    {
        var errors = CandleQueryValidator.Validate(symbol, interval, from, to, limit, time.GetUtcNow(), out var sym, out var iv, out var range);
        if (errors is not null)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var rows = await queries.GetRangeAsync(sym, iv, range.From, range.To, limit ?? 500, ct);
        return TypedResults.Ok(rows);
    }
}
