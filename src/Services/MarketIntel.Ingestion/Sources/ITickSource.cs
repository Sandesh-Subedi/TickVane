using MarketIntel.Domain;

namespace MarketIntel.Ingestion.Sources;

/// <summary>
/// A market data feed. The seam that keeps the platform vendor-neutral: switching from Alpaca to
/// Polygon, Databento or a licensed exchange feed is a new implementation, not a rewrite.
/// Implementations own reconnection and must keep yielding until cancelled.
/// </summary>
public interface ITickSource
{
    string Name { get; }

    IAsyncEnumerable<Tick> StreamAsync(IReadOnlyCollection<Symbol> symbols, CancellationToken cancellationToken);
}

/// <summary>Raised for errors that retrying cannot fix (bad credentials, plan does not include the feed).</summary>
public sealed class FatalSourceException(string message) : Exception(message);
