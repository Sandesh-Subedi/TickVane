using System.Runtime.CompilerServices;
using MarketIntel.Domain;

namespace MarketIntel.Ingestion.Sources;

/// <summary>
/// Geometric-Brownian-motion trade generator for local development, demos and load tests.
/// Lets the whole stack run with zero credentials and zero licensing exposure.
/// </summary>
public sealed class SyntheticTickSource(TimeProvider time, IngestionOptions options) : ITickSource
{
    public string Name => "synthetic";

    public async IAsyncEnumerable<Tick> StreamAsync(
        IReadOnlyCollection<Symbol> symbols,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Deterministic seed per run is not needed here; this is not a security-sensitive RNG.
#pragma warning disable CA5394
        var rng = new Random();
        var prices = symbols.ToDictionary(s => s, _ => 50m + (decimal)(rng.NextDouble() * 450));
        long tradeId = 0;
        var delay = TimeSpan.FromSeconds(1.0 / Math.Max(1, options.SyntheticTicksPerSecond));
        var symbolList = symbols.ToArray();

        while (!cancellationToken.IsCancellationRequested)
        {
            var symbol = symbolList[rng.Next(symbolList.Length)];
            var drift = (decimal)((rng.NextDouble() - 0.5) * 0.002);
            var price = Math.Max(0.01m, decimal.Round(prices[symbol] * (1 + drift), 2));
            prices[symbol] = price;

            yield return new Tick(symbol, price, rng.Next(1, 500), time.GetUtcNow(), ++tradeId, "SYN");
#pragma warning restore CA5394
            await Task.Delay(delay, time, cancellationToken).ConfigureAwait(false);
        }
    }
}
