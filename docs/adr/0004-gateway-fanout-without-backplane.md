# ADR-0004: Gateway fan-out via per-replica Kafka consumers, not a SignalR backplane

**Status:** Accepted

## Context
SignalR scale-out normally uses a Redis backplane: every message published to Redis is re-broadcast to every server. That adds a hop, a single point of failure, and Redis throughput limits.

## Decision
Each gateway replica consumes the candle and trade topics with a **unique, ephemeral consumer group** (it reads the latest messages and commits nothing). Every replica receives every message and pushes only to its own connections. The transport is WebSockets only, so the load balancer needs no sticky sessions.

## Consequences
- Adding a replica adds connection capacity linearly, and losing one only disconnects its clients, who reconnect with jitter.
- Kafka read fan-out grows with the replica count; it's negligible at hundreds of replicas.
- For 1M+ concurrent users, add an edge fan-out tier (for example, CloudFront + API Gateway WebSockets, or a dedicated push service) while keeping the same contract.
