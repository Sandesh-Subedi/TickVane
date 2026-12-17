# Dead-letter growth

**Symptoms:** `DeadLetterGrowth`; messages arriving on `md.dlq.v1`.

Messages land there when the aggregator can't deserialize them (poison messages). Each one carries a `dlq-source` header with `topic/partition/offset`.

1. Look at a sample:
   ```bash
   kubectl -n marketintel run kcat --rm -it --image=edenhill/kcat:1.7.1 -- \
     -b $KAFKA_BOOTSTRAP -X security.protocol=SASL_SSL -X sasl.mechanisms=SCRAM-SHA-512 \
     -X sasl.username=... -X sasl.password=... -t md.dlq.v1 -C -c 5 -f '%h %s\n'
   ```
2. Typical causes: a producer deployed with a schema change without bumping the topic version (`md.trades.v2`), or a bug in a new vendor parser.
3. Fix the producer. Dead-lettered trades are **not** in the candles. If the volume matters, replay them after the fix with a one-off job that re-publishes to `md.trades.v1`. The idempotent upserts make the replay safe.
