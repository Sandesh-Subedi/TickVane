# Changelog — TickVane

All notable changes are recorded here, newest first. Each entry is one feature branch merged into `main`
(merge commits carry the full notes: summary, details, how to test, risks).

## [Unreleased]

### Small-server mode (`fix/small-server`)
- **Added** `deploy/free/docker-compose.small.yml` (≈4 GB total memory limits) and `compose-files.sh`, which applies
  it automatically on servers with < 9 GB RAM, so the stack runs on a 1 OCPU / 6 GB Always Free instance when
  Oracle has no 2 OCPU / 12 GB capacity. `install.sh`, `update.sh` and the backup cron use it.

### Auto-deploy for the free server + clean build (`feat/auto-deploy-free`)
- **Added** `deploy-free.yml`: after CI succeeds on `main`, redeploys the free server over SSH with a pinned
  host key, then smoke-tests `https://tickvane.duckdns.org/health/ready`. Off until `FREE_DEPLOY_ENABLED=true`.
- **Added** `deploy/free/enable-auto-deploy.sh`: creates a dedicated SSH key restricted (forced command) to running
  `update.sh` only, and prints the exact GitHub secrets to add.
- **Fixed** analyzer warnings: source-generated logging in KafkaClientFactory (CA1873), static DeadLetter (CA1822),
  concrete list in tests (CA1859).
- **Docs** removed the GitHub token step (repository is public).

### Dashboard on GitHub Pages (`feat/github-pages`)
- **Added** `.github/workflows/pages.yml`: builds and publishes the dashboard to
  https://sandesh-subedi.github.io/TickVane/ (free for public repos), pointing at the backend on
  https://tickvane.duckdns.org (API, live stream, Keycloak sign-in).
- **Added** build-time Content-Security-Policy meta tag (GitHub Pages cannot send headers);
  `VITE_BASE_PATH` support; OIDC redirect URIs respect the base path.
- **Changed** Keycloak realm and gateway CORS allow the GitHub Pages origin alongside the server's own origin.

### Free hosting, one-command setup, CI fully green (`fix/compile`)
- **Added** `deploy/free/`: $0 production on a single Oracle Cloud Always Free ARM server: Caddy (automatic
  Let's Encrypt HTTPS, single origin), Keycloak (self-hosted sign-in, PKCE, audience mapper), private-network-only
  Kafka/TimescaleDB, memory limits sized for 12 GB, nightly `pg_dumpall` backups, `install.sh` and `update.sh`.
- **Added** `setup.sh`: one command for local development (generates secrets, starts the stack, waits for health).
- **Changed** Gateway `Auth:RequiredScope` may be empty (Keycloak grants API access via audience);
  Kafka `AllowPlaintextOnPrivateNetwork` explicit opt-in for single-host Production.
- **Fixed** missing `using OpenTelemetry;` (UseOtlpExporter), lowercase image names in CI, Docker restore/publish
  cache-mount bug (NETSDK1064), Terraform formatting (fmt check now enforced).

### Fix: CI green (`fix/ci-green`)
- **Security** Pinned transitive `Microsoft.Bcl.Cryptography` to 10.0.16 (CVE-2026-128145, high-severity DoS)
  via central transitive pinning; NuGet audit had correctly failed restore.
- **Fixed** `infra/terraform/modules/secrets` was never committed: the root `.gitignore` rule `secrets/` matched it.
  The rule is now anchored to the repository root.
- **Removed** unused package versions (Microsoft.Extensions.Hosting, Http.Resilience).

### Dependencies (Dependabot PRs #1–#7, #9 and follow-ups)
- GitHub Actions: setup-node 7, upload-artifact 7, trivy-action 0.36, setup-buildx 4, gitleaks 3.
- Web: TypeScript 7 (native compiler; verified typecheck/tests/build), @types/node 26, SignalR 11 (#8).
- .NET: Confluent.Kafka 2.16, Npgsql 11, OpenTelemetry 1.21/1.22, ASP.NET Core 10.0.16 servicing patches,
  Test SDK 18, coverlet 10, Testcontainers 4.17.
- **Held** xunit.runner.visualstudio at 3.1.5 (4.x needs xUnit v3); Dependabot ignores its major updates until migration.
- **Removed** unused Testcontainers.Kafka and stale generated lock files.

### Rename: Market Intelligence Platform → TickVane (`chore/rename-tickvane`)
- **Changed** product name, solution (`TickVane.sln`), all .NET projects/namespaces (`TickVane.*`), telemetry
  names (`tickvane.*` metrics, `tickvane-*` service names), container images (`tickvane/*`), Kubernetes namespace,
  Terraform resource names and Secrets Manager paths (`tickvane/<env>/*`), DB login users (`tickvane_writer`,
  `tickvane_reader`), Cognito resource server (`tickvane-api`), web package, docs.
- **Unchanged** wire contracts and Kafka topics (`md.trades.v1`, `md.candles.1m.v1`), DB schema `market`.
- **Action** local databases created before this change: run `docker compose down -v` once (migration checksums changed;
  no deployed environment existed yet).

### Feature: multi-timeframe charts (`feat/multi-timeframe`)
- **Added** 5m, 15m, 1h and 1d candles as TimescaleDB continuous aggregates over the 1-minute table
  (real-time mode, exact VWAP roll-up; daily bars follow the New York trading day, built hierarchically from 1h).
- **Added** `interval` query parameter on `GET /api/v1/candles/{symbol}` (whitelisted relations, per-interval
  max range and default lookback) and `GET /api/v1/intervals`.
- **Added** timeframe selector in the dashboard; higher timeframes update live from trades and re-sync their
  last bars from the server each minute (no client-side volume drift).
- **Tests** interval parsing/whitelisting/range rules (.NET), higher-timeframe folding and daily-bar rules (web).

### Operations: observability, alerting, load tests, runbooks (`feat/observability`)
- **Added** Amazon Managed Prometheus workspace, alert rules (99.9% API SLO multi-window burn rate,
  candle freshness, no-ticks during market hours, reconnect storms, late ticks, produce errors, DLQ,
  slow DB writes, gateway capacity) routed through Alertmanager → SNS (optional email).
- **Added** MSK consumer-lag CloudWatch alarm for the aggregator group.
- **Added** OTel Collector config (tail sampling: errors + slow + 5% baseline; X-Ray traces; AMP metrics).
- **Added** k6 load tests: REST history at 500 rps and SignalR WebSocket soak; capacity procedure.
- **Added** runbooks: incident response, vendor outage, consumer lag, DLQ, DB failover, credential rotation.

### Fix: deploys are opt-in until AWS exists (`fix/deploy-gate`)
- **Changed** Deploy workflow runs only when repository variable `DEPLOY_ENABLED=true`, so merges don't produce failing deploy runs before infrastructure is provisioned.

### Delivery: CD pipeline, environment overlays, supply-chain security (`feat/cd-pipeline`)
- **Added** `deploy.yml`: main → staging, `v*` tags → production (approval), keyless AWS via OIDC,
  arm64 images cross-compiled, cosign keyless signing + SPDX SBOM attestations, SPA to S3/CloudFront,
  two-phase rollout gated on the Flyway migration Job, smoke test, automatic rollback.
- **Added** Kustomize `staging`/`production` overlays, `deploy/render.sh`, External Secrets store,
  Kyverno policies (signed images only, digests, limits, read-only root FS, no `:latest`).
- **CI** renders both overlays and validates them with kubeconform (incl. CRD schemas).
- **Docs** `docs/DEPLOYMENT.md` (flow, releases, rollback, required environment variables).

### Infrastructure: AWS foundation in Terraform (`feat/aws-infrastructure`)
- **Added** Terraform modules for VPC, EKS (Graviton, Pod Identity), MSK (TLS/SCRAM/KMS, RF=3, min ISR=2),
  Timescale Cloud + VPC peering, Cognito (PKCE SPA client + API scope), CloudFront/S3/WAF edge, immutable ECR,
  keyless GitHub OIDC deploy role, Secrets Manager, and cluster add-ons (ALB controller, External Secrets,
  metrics-server, Kyverno, OTel Collector). Staging and production environment roots with separate sizing.
- **Changed** DB login users are created by Flyway (`V2__app_users.sql`, placeholders) everywhere; removed `db/init`.
- **CI** Terraform validate for every root + Checkov scan (format check advisory).
- **Risk** Timescale provider attributes may need adjusting to the installed provider version.

## 1.0.0 — Initial platform
- Ingestion (Alpaca/synthetic → Kafka), Aggregation (event-time 1m candles, effectively-once), Gateway (OIDC REST + SignalR).
- React dashboard, TimescaleDB schema, Docker Compose, EKS manifests, CI (tests, CodeQL, Trivy, gitleaks), docs and ADRs.
