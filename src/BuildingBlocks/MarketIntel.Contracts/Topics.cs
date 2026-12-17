namespace MarketIntel.Contracts;

/// <summary>
/// Kafka topic names. Versioned in the name: a breaking schema change ships as a new topic and
/// consumers migrate at their own pace, which is what makes independent deploys safe.
/// </summary>
public static class Topics
{
    /// <summary>Raw trades, keyed by symbol (so one partition owns one symbol, preserving order).</summary>
    public const string Trades = "md.trades.v1";

    /// <summary>Closed 1-minute candles, keyed by symbol.</summary>
    public const string Candles1m = "md.candles.1m.v1";

    /// <summary>Messages that could not be deserialized/processed, for offline inspection.</summary>
    public const string DeadLetter = "md.dlq.v1";
}

/// <summary>Kafka header names.</summary>
public static class Headers
{
    public const string SchemaVersion = "schema-version";
    public const string ContentType = "content-type";
    public const string Source = "source";
}
