# Runbooks

Each alert links to one of these. Keep them short, specific, and up to date after every incident.

| Runbook | Alerts |
|---|---|
| [incident-response.md](incident-response.md) | Any page; how to run an incident |
| [vendor-outage.md](vendor-outage.md) | `NoTicksIngested`, `SourceReconnectStorm` |
| [consumer-lag.md](consumer-lag.md) | `CandleFreshnessSloBreached`, aggregation lag alarm, `KafkaProduceErrors` |
| [dlq-growth.md](dlq-growth.md) | `DeadLetterGrowth` |
| [db-failover.md](db-failover.md) | `DbWriteSlow`, readiness failures on `timescale` |
| [rotate-db-credentials.md](rotate-db-credentials.md) | Scheduled rotation or suspected leak |

Handy commands:

```bash
aws eks update-kubeconfig --name marketintel-prod --region us-east-1
kubectl -n marketintel get pods -o wide
kubectl -n marketintel logs deploy/aggregation --since=15m | jq 'select(.LogLevel != "Information")'
kubectl -n marketintel rollout undo deployment/gateway
```
