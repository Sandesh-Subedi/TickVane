using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace TickVane.Infrastructure;

/// <summary>
/// One Meter and ActivitySource for the whole platform. Metric names follow OpenTelemetry semantic
/// conventions (dot-separated, unit suffix in metadata) so dashboards/alerts are uniform across services.
/// </summary>
public static class Telemetry
{
    public const string Name = "TickVane";

    public static readonly ActivitySource ActivitySource = new(Name);
    public static readonly Meter Meter = new(Name);

    public static readonly Counter<long> TicksIngested = Meter.CreateCounter<long>("tickvane.ticks.ingested", "{tick}");
    public static readonly Counter<long> TicksRejected = Meter.CreateCounter<long>("tickvane.ticks.rejected", "{tick}");
    public static readonly Counter<long> TicksLate = Meter.CreateCounter<long>("tickvane.ticks.late", "{tick}");
    public static readonly Counter<long> CandlesEmitted = Meter.CreateCounter<long>("tickvane.candles.emitted", "{candle}");
    public static readonly Counter<long> ProduceErrors = Meter.CreateCounter<long>("tickvane.kafka.produce_errors", "{error}");
    public static readonly Counter<long> DeadLettered = Meter.CreateCounter<long>("tickvane.messages.dead_lettered", "{message}");
    public static readonly Counter<long> SourceReconnects = Meter.CreateCounter<long>("tickvane.source.reconnects", "{reconnect}");
    public static readonly Histogram<double> DbWriteDuration = Meter.CreateHistogram<double>("tickvane.db.write.duration", "ms");
    public static readonly Histogram<double> EndToEndLatency = Meter.CreateHistogram<double>("tickvane.pipeline.latency", "ms",
        "Exchange event time to candle persisted / pushed.");
    public static readonly UpDownCounter<long> ActiveConnections = Meter.CreateUpDownCounter<long>("tickvane.signalr.connections", "{connection}");
}
