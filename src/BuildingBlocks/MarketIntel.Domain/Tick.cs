namespace MarketIntel.Domain;

/// <summary>A single executed trade.</summary>
/// <param name="Symbol">Instrument.</param>
/// <param name="Price">Execution price. decimal, never double: money must not drift.</param>
/// <param name="Size">Shares/units traded.</param>
/// <param name="Timestamp">Exchange event time (UTC). Aggregation is keyed on this, not arrival time.</param>
/// <param name="TradeId">Vendor trade id, used for de-duplication on replay.</param>
/// <param name="Exchange">Venue code.</param>
public sealed record Tick(
    Symbol Symbol,
    decimal Price,
    long Size,
    DateTimeOffset Timestamp,
    long TradeId,
    string Exchange)
{
    /// <summary>Basic invariants. Bad vendor data is rejected at the edge, not deep in the pipeline.</summary>
    public bool IsValid => Price > 0m && Size > 0 && Timestamp.Offset == TimeSpan.Zero;
}
