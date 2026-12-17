using System.Collections.Frozen;
using MarketIntel.Contracts;
using MarketIntel.Domain;
using MarketIntel.Gateway.Api;
using Npgsql;

namespace MarketIntel.Gateway.Data;

/// <summary>Read side for historical candles. Uses a read-only DB role and the (symbol, bucket) primary key index.</summary>
public interface ICandleQueries
{
    Task<IReadOnlyList<CandleMessage>> GetRangeAsync(Symbol symbol, CandleInterval interval, DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken ct);
}

public sealed class CandleQueries(NpgsqlDataSource dataSource) : ICandleQueries
{
    // Newest-first with LIMIT, then reversed: "last N bars" is the dominant chart query and stays index-only.
    // The relation name comes only from the CandleInterval whitelist, never from the request.
    private static readonly FrozenDictionary<string, string> SqlByInterval = CandleInterval.All.ToFrozenDictionary(
        i => i.Code,
        i => $"""
            SELECT symbol, bucket, open, high, low, close, volume, trade_count, coalesce(vwap, close)
            FROM {i.Relation}
            WHERE symbol = @symbol AND bucket >= @from AND bucket < @to
            ORDER BY bucket DESC
            LIMIT @limit;
            """);

    public async Task<IReadOnlyList<CandleMessage>> GetRangeAsync(Symbol symbol, CandleInterval interval, DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand(SqlByInterval[interval.Code]);
        cmd.Parameters.AddWithValue("symbol", symbol.Value);
        cmd.Parameters.AddWithValue("from", from.UtcDateTime);
        cmd.Parameters.AddWithValue("to", to.UtcDateTime);
        cmd.Parameters.AddWithValue("limit", limit);

        var rows = new List<CandleMessage>(limit);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rows.Add(new CandleMessage(
                reader.GetString(0),
                new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc)),
                interval.Seconds,
                reader.GetDecimal(2), reader.GetDecimal(3), reader.GetDecimal(4), reader.GetDecimal(5),
                reader.GetInt64(6), reader.GetInt32(7), reader.GetDecimal(8)));
        }

        rows.Reverse();
        return rows;
    }
}
