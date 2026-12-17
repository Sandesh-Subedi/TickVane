using System.ComponentModel.DataAnnotations;

namespace MarketIntel.Ingestion;

public enum SourceKind
{
    Synthetic,
    Alpaca,
}

public sealed class IngestionOptions
{
    public const string Section = "Ingestion";

    public SourceKind Source { get; set; } = SourceKind.Synthetic;

    /// <summary>Comma-separated or array. Free IEX plans cap the number of symbols per connection.</summary>
    [Required, MinLength(1)]
    public string[] Symbols { get; set; } = [];

    [Range(1, 10_000)]
    public int SyntheticTicksPerSecond { get; set; } = 50;

    /// <summary>Bounded buffer between the socket reader and Kafka. Bounded = memory can never run away.</summary>
    [Range(1_000, 1_000_000)]
    public int BufferCapacity { get; set; } = 100_000;
}

public sealed class AlpacaOptions
{
    public const string Section = "Alpaca";

    public string? KeyId { get; set; }

    public string? SecretKey { get; set; }

    /// <summary>"iex" (free) or "sip" (paid, consolidated tape).</summary>
    [RegularExpression("^(iex|sip|delayed_sip)$")]
    public string Feed { get; set; } = "iex";

    // Note: [Url] only accepts http/https/ftp, so wss:// is validated in Program instead.
    public string BaseUrl { get; set; } = "wss://stream.data.alpaca.markets/v2";

    /// <summary>
    /// Sale-condition codes that must not update OHLC per consolidated-tape rules (average-price,
    /// out-of-sequence, official open/close prints, etc.). Verify against the CTA/UTP specs for your feed.
    /// </summary>
    public string[] ExcludedConditions { get; set; } = ["W", "Z", "U", "C", "N", "R", "4", "7", "M", "Q"];

    public TimeSpan MaxBackoff { get; set; } = TimeSpan.FromSeconds(30);
}
