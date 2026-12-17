using MarketIntel.Aggregation;
using MarketIntel.Aggregation.Storage;
using MarketIntel.Domain;
using Microsoft.Extensions.Options;
using Npgsql;
using Testcontainers.PostgreSql;
using static MarketIntel.TestKit.Ticks;

namespace MarketIntel.IntegrationTests;

public sealed class TimescaleFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder()
        .WithImage("timescale/timescaledb:latest-pg17")
        .Build();

    public NpgsqlDataSource DataSource { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        DataSource = NpgsqlDataSource.Create(_container.GetConnectionString());
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "migrations"), "V*.sql").Order())
        {
            // Mimic Flyway placeholder substitution.
            var sql = (await File.ReadAllTextAsync(file))
                .Replace("${writer_password}", "it-writer", StringComparison.Ordinal)
                .Replace("${reader_password}", "it-reader", StringComparison.Ordinal);
            await using var cmd = DataSource.CreateCommand(sql);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public async Task DisposeAsync()
    {
        await DataSource.DisposeAsync();
        await _container.DisposeAsync();
    }
}

[Trait("Category", "Integration")]
public class TimescaleCandleStoreTests(TimescaleFixture db) : IClassFixture<TimescaleFixture>
{
    private TimescaleCandleStore Store() => new(db.DataSource, Options.Create(new AggregationOptions { ConsumerGroup = "it" }));

    private static Candle Candle(string symbol, int minute, decimal close) =>
        new(Symbol.Parse(symbol), T0.AddMinutes(minute), TimeSpan.FromMinutes(1), 100m, Math.Max(100m, close), Math.Min(100m, close), close, 10, 2, 100.5m);

    [Fact]
    public async Task Upsert_is_idempotent_and_last_write_wins()
    {
        var store = Store();
        store.Commit([Candle("AAPL", 0, 101m), Candle("MSFT", 0, 99m)], []);
        store.Commit([Candle("AAPL", 0, 102m)], []); // replayed/corrected bar

        await using var cmd = db.DataSource.CreateCommand("SELECT count(*), max(close) FROM market.candles_1m WHERE symbol = 'AAPL'");
        await using var r = await cmd.ExecuteReaderAsync();
        await r.ReadAsync();
        Assert.Equal(1L, r.GetInt64(0));
        Assert.Equal(102m, r.GetDecimal(1));
    }

    [Fact]
    public void Checkpoints_never_move_backwards()
    {
        var store = Store();
        store.Commit([], [new PartitionCheckpoint("md.trades.v1", 3, T0.AddMinutes(5))]);
        store.Commit([], [new PartitionCheckpoint("md.trades.v1", 3, T0.AddMinutes(2))]);
        Assert.Equal(T0.AddMinutes(5), store.LoadCheckpoint("md.trades.v1", 3));
        Assert.Null(store.LoadCheckpoint("md.trades.v1", 99));
    }

    [Fact]
    public async Task Database_constraints_reject_impossible_bars()
    {
        var bad = new Candle(Symbol.Parse("AAPL"), T0.AddMinutes(30), TimeSpan.FromMinutes(1), 100m, 90m, 95m, 100m, 1, 1, 100m); // high < low
        Assert.Throws<PostgresException>(() => Store().Commit([bad], []));
        await Task.CompletedTask;
    }
}
