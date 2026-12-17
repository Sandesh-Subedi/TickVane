# Vendor outage / no ticks

**Symptoms:** `NoTicksIngested` during market hours; chart shows no new candles; `SourceReconnectStorm`.

1. Is the market open? Check the exchange calendar (holiday or half day). If closed, silence the alert.
2. Check the vendor status page (Alpaca: status.alpaca.markets).
3. Check ingestion logs:
   ```bash
   kubectl -n marketintel logs deploy/ingestion --since=15m | grep -E "Fatal|rejected|Reconnecting"
   ```
   - `Alpaca rejected the session: 402/401`: credentials are wrong or revoked. Rotate the key in Secrets Manager (`marketintel/<env>/alpaca`), then `kubectl -n marketintel rollout restart deploy/ingestion`.
   - `406 connection limit exceeded`: a second process is using the same key (an old pod, or someone's laptop). Only one connection is allowed per key; ingestion uses the `Recreate` strategy for this reason.
   - `409 insufficient subscription`: the feed (`sip`) isn't included in the plan. Use `iex` or upgrade.
4. If the vendor is down, there's nothing to fix on our side. Post a status-page notice. Candles resume automatically; there's no backfill for the gap unless the vendor offers a historical API.
