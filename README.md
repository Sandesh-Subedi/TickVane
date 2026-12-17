# Market Intelligence Platform

Real-time equity market data platform. It ingests live trades, builds 1-minute OHLCV candles as a stream in memory, stores them in TimescaleDB, and pushes them to a React dashboard over WebSockets.

**Stack:** .NET 10 (LTS) · Apache Kafka · TimescaleDB · ASP.NET Core SignalR · React 19 + TradingView Lightweight Charts · Docker · Kubernetes (AWS EKS)

```mermaid
flowchart LR
  A[Alpaca WebSocket<br/>or Synthetic] -->|trades| I[Ingestion]
  I -->|md.trades.v1<br/>key=symbol| K[(Kafka)]
  K --> AG[Aggregation<br/>per-partition accumulators]
  AG -->|upsert + checkpoint<br/>one transaction| DB[(TimescaleDB<br/>hypertable)]
  AG -->|md.candles.1m.v1| K
  K --> G[Gateway<br/>REST + SignalR]
  DB -->|history| G
  G -->|WebSocket push| W[React dashboard]
```

## Quick start (no API keys needed)

Prerequisites: Docker Desktop.

```bash
cp .env.example .env        # defaults use the built-in synthetic feed
docker compose up --build
```

Open **http://localhost:5173**. Candles start appearing about a minute after startup.

To use real Alpaca data, set these values in `.env` and restart:

```
INGESTION__SOURCE=Alpaca
ALPACA__KEYID=...
ALPACA__SECRETKEY=...
```

Never commit `.env`. It is git-ignored, and CI runs a secret scanner.

## Repository layout

| Path | What it is |
|---|---|
| `src/BuildingBlocks/MarketIntel.Domain` | Pure aggregation logic (candles, watermarks, offsets). No dependencies. |
| `src/BuildingBlocks/MarketIntel.Contracts` | Versioned Kafka message contracts (source-generated JSON). |
| `src/BuildingBlocks/MarketIntel.Infrastructure` | Shared defaults: Kafka clients, OpenTelemetry, health checks, logging. |
| `src/Services/MarketIntel.Ingestion` | Vendor feed → Kafka. Pluggable `ITickSource` (Alpaca, Synthetic). |
| `src/Services/MarketIntel.Aggregation` | Kafka → 1m candles → TimescaleDB + Kafka. Effectively-once. |
| `src/Services/MarketIntel.Gateway` | Authenticated REST history + SignalR real-time hub. |
| `web/` | React + TypeScript dashboard. |
| `db/migrations` | Flyway SQL migrations (hypertable, compression, continuous aggregates, roles). |
| `infra/terraform` | AWS infrastructure as code: VPC, EKS, MSK, Timescale Cloud, Cognito, CloudFront/WAF, ECR, keyless CI role. |
| `deploy/k8s` | Kustomize manifests for EKS (restricted PSS, NetworkPolicies, HPA, PDB, ALB). |
| `tests/` | Unit, crash-recovery, security, and Testcontainers integration tests. |
| `docs/` | Architecture, threat model, ADRs, production-readiness checklist. |

## Development

```bash
dotnet build MarketIntel.sln
dotnet test MarketIntel.sln --filter "Category!=Integration"   # fast unit tests
dotnet test tests/MarketIntel.IntegrationTests                  # needs Docker
cd web && npm ci && npm run dev && npm test
```

Run the infrastructure in Docker and a service from your IDE:

```bash
docker compose up kafka kafka-init timescaledb db-migrate
dotnet run --project src/Services/MarketIntel.Gateway   # uses appsettings.Development.json
```

## Documentation

- [Architecture and correctness guarantees](docs/ARCHITECTURE.md)
- [Threat model and security controls](docs/SECURITY.md)
- [Architecture Decision Records](docs/adr/)
- [Deployment, releases and rollback](docs/DEPLOYMENT.md)
- [Runbooks](docs/runbooks/) and [load tests](loadtest/)
- [Production readiness and launch checklist](docs/PRODUCTION_READINESS.md)

## License

Proprietary. All rights reserved. See [LICENSE](LICENSE). Third-party notices are in [NOTICE](NOTICE).
