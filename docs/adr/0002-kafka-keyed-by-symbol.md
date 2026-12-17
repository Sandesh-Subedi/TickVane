# ADR-0002: Kafka as the backbone, keyed by symbol

**Status:** Accepted

## Context
Ingestion, processing, and serving must scale and deploy independently, and we need to be able to replay after bugs or outages.

## Decision
- Kafka topics are versioned in their names (`md.trades.v1`). A breaking change means a new topic, not an in-place change.
- Messages are **keyed by symbol**. Kafka guarantees order per partition, so one aggregator owns a symbol at a time, with no locks and no cross-instance coordination.
- Producers are idempotent with `acks=all`. Consumers store offsets manually, only after side effects are durable.
- Managed service in production: **Amazon MSK** with SASL/SCRAM and TLS.

## Alternatives considered
- **Redis Streams:** simpler, but weaker durability and replay semantics at scale.
- **Kinesis:** viable on AWS, but Kafka keeps us portable and gives us the Kafka ecosystem.
- **NATS JetStream:** excellent latency, smaller ecosystem and fewer people know it.
