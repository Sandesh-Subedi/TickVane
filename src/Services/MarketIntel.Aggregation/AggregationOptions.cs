using System.ComponentModel.DataAnnotations;

namespace MarketIntel.Aggregation;

public sealed class AggregationOptions
{
    public const string Section = "Aggregation";

    /// <summary>All aggregator replicas share this group so Kafka spreads partitions (and symbols) across them.</summary>
    [Required]
    public string ConsumerGroup { get; set; } = "aggregation-1m";

    /// <summary>How often closed windows are flushed to storage. Lower = fresher bars, more DB round-trips.</summary>
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    public TimeSpan AllowedLateness { get; set; } = TimeSpan.FromSeconds(2);

    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromSeconds(5);
}
