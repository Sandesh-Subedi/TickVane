using System.Collections.Concurrent;
using MarketIntel.Contracts;
using MarketIntel.Domain;
using MarketIntel.Gateway.Security;
using MarketIntel.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace MarketIntel.Gateway.Hubs;

/// <summary>Lightweight per-trade update pushed to browsers (coalesced server-side).</summary>
public sealed record TradeUpdate(string S, decimal P, long V, DateTimeOffset T);

/// <summary>Strongly typed client contract — renames are compile errors, not silent runtime breaks.</summary>
public interface IMarketClient
{
    Task Candle(CandleMessage candle);

    Task Trades(IReadOnlyList<TradeUpdate> trades);
}

/// <summary>
/// Real-time push hub. Each symbol is a SignalR group. Inputs are validated through <see cref="Symbol"/>
/// and capped per connection so one client cannot exhaust server memory or fan-out.
/// </summary>
[Authorize(Policy = Policies.MarketDataRead)]
public sealed class MarketHub(SubscriptionRegistry registry) : Hub<IMarketClient>
{
    public const string Path = "/hubs/market";
    public const int MaxSymbolsPerConnection = 50;

    public async Task<string[]> Subscribe(string[] symbols)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        if (symbols.Length > MaxSymbolsPerConnection)
        {
            throw new HubException($"At most {MaxSymbolsPerConnection} symbols per request.");
        }

        var accepted = new List<string>(symbols.Length);
        foreach (var raw in symbols)
        {
            if (!Symbol.TryParse(raw, out var symbol))
            {
                continue; // silently skip invalid input; never echo it back
            }

            if (!registry.TryAdd(Context.ConnectionId, symbol.Value, MaxSymbolsPerConnection))
            {
                throw new HubException($"Subscription limit of {MaxSymbolsPerConnection} reached.");
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, symbol.Value);
            accepted.Add(symbol.Value);
        }

        return [.. accepted];
    }

    public async Task Unsubscribe(string[] symbols)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        foreach (var raw in symbols.Take(MaxSymbolsPerConnection))
        {
            if (Symbol.TryParse(raw, out var symbol) && registry.Remove(Context.ConnectionId, symbol.Value))
            {
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, symbol.Value);
            }
        }
    }

    public override Task OnConnectedAsync()
    {
        Telemetry.ActiveConnections.Add(1);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        Telemetry.ActiveConnections.Add(-1);
        registry.RemoveConnection(Context.ConnectionId); // SignalR removes group membership itself
        return base.OnDisconnectedAsync(exception);
    }
}

/// <summary>Tracks subscriptions per connection (limits) and per symbol (so we only push what someone watches).</summary>
public sealed class SubscriptionRegistry
{
    private readonly ConcurrentDictionary<string, HashSet<string>> _byConnection = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _watchers = new(StringComparer.Ordinal);

    public bool TryAdd(string connectionId, string symbol, int limit)
    {
        var set = _byConnection.GetOrAdd(connectionId, _ => new HashSet<string>(StringComparer.Ordinal));
        lock (set)
        {
            if (set.Contains(symbol))
            {
                return true;
            }

            if (set.Count >= limit)
            {
                return false;
            }

            set.Add(symbol);
        }

        _watchers.AddOrUpdate(symbol, 1, (_, n) => n + 1);
        return true;
    }

    public bool Remove(string connectionId, string symbol)
    {
        if (!_byConnection.TryGetValue(connectionId, out var set))
        {
            return false;
        }

        bool removed;
        lock (set)
        {
            removed = set.Remove(symbol);
        }

        if (removed)
        {
            Decrement(symbol);
        }

        return removed;
    }

    public void RemoveConnection(string connectionId)
    {
        if (_byConnection.TryRemove(connectionId, out var set))
        {
            lock (set)
            {
                foreach (var s in set)
                {
                    Decrement(s);
                }
            }
        }
    }

    public bool IsWatched(string symbol) => _watchers.TryGetValue(symbol, out var n) && n > 0;

    public int ConnectionCount => _byConnection.Count;

    private void Decrement(string symbol)
    {
        var remaining = _watchers.AddOrUpdate(symbol, 0, (_, n) => Math.Max(0, n - 1));
        if (remaining == 0)
        {
            _watchers.TryRemove(new KeyValuePair<string, int>(symbol, 0));
        }
    }
}
