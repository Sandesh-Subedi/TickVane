# Load tests (k6)

| Script | What it proves | Pass criteria |
|---|---|---|
| `rest-history.js` | The history API holds its SLO at 500 req/s | error rate < 0.1%, p95 < 150 ms, p99 < 400 ms |
| `websocket-soak.js` | Per-pod WebSocket capacity and subscribe latency | p95 connect < 1 s, p95 subscribe < 500 ms, no drops |

```bash
# Local stack (docker compose up) — uses the dev token automatically
k6 run loadtest/rest-history.js
k6 run -e USERS=2000 -e HOLD=5m loadtest/websocket-soak.js

# Staging (never production)
k6 run -e BASE_URL=https://staging.api.example.com -e TOKEN=$TOKEN loadtest/rest-history.js
```

## Finding gateway capacity

1. Pin the staging gateway to **one** replica (disable the HPA temporarily).
2. Run `websocket-soak.js`, increasing `USERS` (5k, 10k, 20k, 40k) until p95 subscribe latency or pod memory crosses its threshold.
3. Take 70% of the breaking point as the **per-pod capacity**. Then:
   - Set the HPA so pods scale out before reaching it (CPU and memory targets in `deploy/k8s/base/gateway.yaml`).
   - Set the `GatewayConnectionsNearCapacity` threshold in `deploy/observability/alert-rules.yaml` to 80% of capacity.
4. Run the load generator from a machine in the **same region**, with `ulimit -n` raised; a laptop runs out of sockets before the server does.

Record results (date, commit, instance type, capacity) in the table below so regressions are visible.

| Date | Commit | Node type | Per-pod sockets | REST p99 @ 500 rps |
|---|---|---|---|---|
| _todo_ | | | | |
