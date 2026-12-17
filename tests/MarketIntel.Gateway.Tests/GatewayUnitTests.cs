using System.Security.Claims;
using MarketIntel.Gateway.Api;
using MarketIntel.Gateway.Hubs;
using MarketIntel.Gateway.Security;

namespace MarketIntel.Gateway.Tests;

public class CandleQueryValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Defaults_to_the_last_day()
    {
        Assert.Null(CandleQueryValidator.Validate("aapl", null, null, null, Now, out var sym, out var range));
        Assert.Equal("AAPL", sym.Value);
        Assert.Equal((Now.AddDays(-1), Now), range);
    }

    [Theory]
    [InlineData("A;B", null, null, null, "symbol")]
    [InlineData("AAPL", 0, 0, null, "from")]
    [InlineData("AAPL", -40, 0, null, "range")]
    [InlineData("AAPL", null, null, 0, "limit")]
    [InlineData("AAPL", null, null, 5001, "limit")]
    public void Rejects_unbounded_or_invalid_queries(string symbol, int? fromDays, int? toDays, int? limit, string field)
    {
        var errors = CandleQueryValidator.Validate(symbol,
            fromDays is null ? null : Now.AddDays(fromDays.Value),
            toDays is null ? null : Now.AddDays(toDays.Value),
            limit, Now, out _, out _);
        Assert.NotNull(errors);
        Assert.Contains(field, errors!.Keys);
    }
}

public class CandleIntervalTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 16, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null, "1m", 60)]
    [InlineData("5m", "5m", 300)]
    [InlineData("15M", "15m", 900)]
    [InlineData("1h", "1h", 3600)]
    [InlineData("1d", "1d", 86400)]
    public void Parses_supported_intervals(string? code, string expected, int seconds)
    {
        Assert.Null(CandleQueryValidator.Validate("AAPL", code, null, null, null, Now, out _, out var iv, out var range));
        Assert.Equal(expected, iv.Code);
        Assert.Equal(seconds, iv.Seconds);
        Assert.Equal(Now - iv.DefaultLookback, range.From);
    }

    [Theory]
    [InlineData("2m")]
    [InlineData("market.candles_1m; DROP TABLE x")]
    [InlineData("1w")]
    public void Rejects_unknown_intervals_instead_of_touching_sql(string code)
    {
        var errors = CandleQueryValidator.Validate("AAPL", code, null, null, null, Now, out _, out _, out _);
        Assert.NotNull(errors);
        Assert.Contains("interval", errors!.Keys);
    }

    [Fact]
    public void Daily_bars_allow_multi_year_ranges_but_minutes_do_not()
    {
        Assert.Null(CandleQueryValidator.Validate("AAPL", "1d", Now.AddYears(-10), Now, null, Now, out _, out _, out _));
        Assert.NotNull(CandleQueryValidator.Validate("AAPL", "1m", Now.AddYears(-1), Now, null, Now, out _, out _, out _));
    }

    [Fact]
    public void Every_interval_maps_to_a_market_schema_relation() =>
        Assert.True(CandleInterval.All.All(i => i.Relation.StartsWith("market.candles_", StringComparison.Ordinal)));
}

public class SubscriptionRegistryTests
{
    [Fact]
    public void Enforces_the_per_connection_limit_and_counts_watchers()
    {
        var r = new SubscriptionRegistry();
        Assert.True(r.TryAdd("c1", "AAPL", 2));
        Assert.True(r.TryAdd("c1", "AAPL", 2)); // idempotent
        Assert.True(r.TryAdd("c1", "MSFT", 2));
        Assert.False(r.TryAdd("c1", "NVDA", 2));

        Assert.True(r.TryAdd("c2", "AAPL", 2));
        r.RemoveConnection("c1");
        Assert.True(r.IsWatched("AAPL"));
        Assert.False(r.IsWatched("MSFT"));

        Assert.True(r.Remove("c2", "AAPL"));
        Assert.False(r.IsWatched("AAPL"));
        Assert.False(r.Remove("c2", "AAPL"));
    }

    [Fact]
    public void Is_safe_under_concurrent_connect_and_disconnect()
    {
        var r = new SubscriptionRegistry();
        Parallel.For(0, 2_000, i =>
        {
            var conn = $"c{i}";
            r.TryAdd(conn, "AAPL", 10);
            r.TryAdd(conn, "MSFT", 10);
            r.RemoveConnection(conn);
        });
        Assert.False(r.IsWatched("AAPL"));
        Assert.Equal(0, r.ConnectionCount);
    }
}

public class ScopeTests
{
    [Theory]
    [InlineData("scope", "openid market-data.read", true)]
    [InlineData("scp", "market-data.read", true)]
    [InlineData("scope", "openid profile", false)]
    [InlineData("scope", "market-data.readwrite", false)]
    public void Requires_the_exact_scope(string claimType, string value, bool expected)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(claimType, value)], "test"));
        Assert.Equal(expected, AuthSetup.HasScope(user, Policies.Scope));
    }
}
