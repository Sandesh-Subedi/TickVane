# Consumer lag / stale candles

**Symptoms:** `CandleFreshnessSloBreached`, the MSK `aggregation-consumer-lag` alarm, or users reporting candles that appear late.

1. Is the aggregator healthy?
   ```bash
   kubectl -n marketintel get pods -l app.kubernetes.io/name=aggregation
   kubectl -n marketintel logs deploy/aggregation --since=10m | grep -E "Crashed|Revoked|Assigned"
   ```
   Frequent `Assigned`/`Revoked` messages mean a rebalance storm. Look for pods being OOM-killed (`kubectl describe pod`) or nodes being drained.
2. Is the database slow? Check `marketintel.db.write.duration` p99. If it's high, see [db-failover.md](db-failover.md). Flushes block the consumer loop, so DB latency becomes lag.
3. Not enough throughput? Scale up to the partition count (12): `kubectl -n marketintel scale deploy/aggregation --replicas=6`. More replicas than partitions does nothing.
4. `KafkaProduceErrors`: check MSK broker health and disk usage in CloudWatch (`KafkaDataLogsDiskUsed`). If disk is full, extend the broker storage (Terraform `msk_volume_gb`) or shorten retention.

Correctness is never at risk from lag. Offsets only move after candles are durable, so the aggregator catches up and produces identical bars.
