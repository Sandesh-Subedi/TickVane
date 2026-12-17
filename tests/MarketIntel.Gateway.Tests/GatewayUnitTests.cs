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
