# Architecture

## 1. Goals

| Goal | Target |
|---|---|
| Freshness | Candle visible to users ≤ 1 s after its minute closes (p99), excluding allowed lateness |
| Live ticks | Trade updates pushed at a fixed 250 ms cadence |
| Correctness | No lost or double-counted trades across crashes, deploys, or rebalances |
| Scale | Horizontal on every tier; the gateway scales linearly with concurrent connections |
| Operability | Any pod can be killed at any time without manual recovery |

## 2. Services

**Ingestion** keeps one WebSocket open to the vendor. It validates trades at the edge (symbol format, positive price and size, UTC timestamps, sale-condition filters) and produces them to `md.trades.v1`, **keyed by symbol**. The producer is idempotent with `acks=all`, so broker failover can't lose or duplicate trades. Exactly one replica runs, because vendor plans allow one stream per key. The `Recreate` deploy strategy enforces that.

**Aggregation** consumes `md.trades.v1` as one consumer group. Kafka assigns partitions, and so whole symbols, to replicas. Each partition gets its own `CandleAggregator`, driven by a single thread, so there are no locks on the hot path. Windows are **event-time** tumbling minutes with a watermark:

```
watermark = max(event time seen) − allowedLateness (2 s)
            (+ wall-clock extrapolation after 5 s of silence, so quiet symbols still close)
```

A window closes when the watermark passes its end. Open and close are chosen by event time, not arrival order, with trade id breaking ties, so out-of-order delivery and replays produce the same bar.

**Gateway** serves `GET /api/v1/candles/{symbol}` from TimescaleDB under a read-only role, and pushes live data over SignalR. Each replica consumes Kafka under its **own** group id, so every replica sees every message and fans it out to its local sockets. No Redis backplane is needed (see ADR-0004).

## 3. Correctness: effectively-once candles

Each flush (every 250 ms) runs these steps in order:

1. Close due windows → candles.
2. Publish candles to `md.candles.1m.v1` and **wait for acks**.
3. In **one DB transaction**, upsert the candles (`ON CONFLICT (symbol, bucket) DO UPDATE`) and the partition checkpoint `closed_through`.
4. Store the Kafka offset `CommitPosition` = the earliest offset still feeding an open window.

On restart or rebalance, the new owner:

- loads `closed_through` and treats ticks for those windows as already done,
- resumes from the committed offset, which is never past an open window, and rebuilds the open windows exactly.

| Crash point | Effect | Why it's safe |
|---|---|---|
| Before 2 | Windows rebuilt from replay | Offsets never passed them |
| Between 2 and 3 | Candle published twice | Consumers key by (symbol, bucket); the DB upsert is idempotent |
| Between 3 and 4 | Ticks re-read | `closed_through` makes them "late"; nothing changes |

The test `Crash_and_replay_produces_exactly_the_same_candles_as_an_uninterrupted_run` checks this end to end. Partial windows are **never** emitted on shutdown or rebalance; they are discarded and rebuilt by the next owner.

## 4. Storage

- `market.candles_1m` is a hypertable with 1-day chunks, PK `(symbol, bucket)`, and `numeric` prices. `CHECK` constraints reject impossible bars (for example, `high < low`).
- Compression after 7 days, segmented by symbol, typically cuts storage by about 90%.
- `market.candles_1h` is a **continuous aggregate over the 1-minute table**. Higher timeframes are derived incrementally inside the database, so the hot path never runs `time_bucket` over raw ticks.
- Raw trades stay in Kafka (7-day retention) for replay. To keep tick history longer, add a tiered-storage or S3 sink rather than writing ticks to Postgres.

## 5. Scaling model

| Tier | Scales by | Limit / next step |
|---|---|---|
| Ingestion | Vendor connections | One per key. Shard symbols across keys for full-market coverage |
| Kafka | Partitions (12 → raise when needed) | MSK handles millions of msgs/s |
| Aggregation | Replicas ≤ partitions | CPU per symbol is tiny; a single replica handles thousands of symbols |
| Gateway | Replicas (HPA on CPU/memory) | Plan for roughly 10k–50k sockets per pod and load-test to confirm. Edge fan-out (CloudFront/WebSocket API) for 1M+ |
| TimescaleDB | Read replicas for history; writes are a few rows per symbol per minute | Writes are tiny. History reads are cache-friendly (output cache + CDN) |

**Gateway fan-out math:** each replica receives the whole candle stream (S symbols × 1 msg/min) plus coalesced trades (at most 4 msgs/s per watched symbol). That is negligible per pod; the cost is socket count, which scales out horizontally.

## 6. Observability

- **Traces/metrics:** OpenTelemetry → OTLP → collector (AWS Managed Prometheus + X-Ray or Grafana).
- **Key SLIs:** `marketintel.pipeline.latency` (stage = ingest | candle), `marketintel.ticks.late`, `marketintel.ticks.rejected`, `marketintel.kafka.produce_errors`, `marketintel.db.write.duration`, `marketintel.signalr.connections`, and consumer lag (from MSK/Burrow).
- **Logs:** structured JSON to stdout, with no secrets or tokens.
- **Probes:** `/health/live` (process) and `/health/ready` (Kafka + DB) are separate, so a dependency blip doesn't cause restart storms.
