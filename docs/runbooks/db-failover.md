# Database slow or failing over

**Symptoms:** `DbWriteSlow`, gateway or aggregation readiness failing on the `timescale` check, 5xx errors on `/api/v1/candles`.

1. Check the Timescale Cloud console: CPU, memory, connections, and HA failover events.
2. During an HA failover (production has an HA replica), expect 30–60 s of errors. The aggregator retries by crashing and restarting, then replays from the committed offset. Nothing is lost.
3. Connection exhaustion: the writer pool is capped at 20 per pod and the reader at 50. Check `SELECT count(*), usename FROM pg_stat_activity GROUP BY 2;` and scale the instance or lower the pool sizes.
4. Slow history reads: make sure queries hit `(symbol, bucket)`, and that compression jobs aren't running during market hours (`timescaledb_information.jobs`).
5. Long-term: add a read replica for the gateway's `TimescaleReadOnly` connection string.
