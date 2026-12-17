# Production readiness and launch checklist

This repo is a production-grade foundation. Below is what still stands between it and paying users, roughly in order. Items marked ⚠️ are blockers.

## 1. Business and legal (do these first)

- [ ] ⚠️ **Market-data redistribution rights.** Showing real-time exchange prices to third parties generally requires (a) a vendor plan that permits redistribution, and (b) exchange agreements and per-user fees (professional vs. non-professional subscribers). A personal Alpaca data subscription is for your own use. Talk to Alpaca's partnerships team (Broker API / data redistribution), or use a vendor licensed for display (for example Polygon/Massive, Databento, Xignite, Intrinio). The `ITickSource` interface makes switching providers a single new class.
- [ ] ⚠️ **Delayed vs. real-time tiers.** Free tiers can often show 15-minute-delayed data with far lighter licensing. That's a common go-to-market path.
- [ ] Terms of Service, Privacy Policy, "not investment advice" disclaimer, cookie consent (EU).
- [ ] Company entity, trademark search for the product name, vendor DPAs.
- [ ] Attribution: TradingView Lightweight Charts™ requires the attribution link (already in the footer and NOTICE).

## 2. Infrastructure (AWS)

- [ ] Terraform for VPC (3 AZs), EKS, MSK (3 brokers, SASL/SCRAM, TLS), Timescale Cloud or HA Postgres, ECR, S3 + CloudFront (SPA), ACM, WAF, Route 53, Secrets Manager, External Secrets Operator, AWS Load Balancer Controller.
- [ ] Separate AWS accounts for dev/staging/prod (AWS Organizations + SSO).
- [ ] Kafka topics created by Terraform with replication factor 3 and `min.insync.replicas=2`.
- [ ] Database: PITR backups, a tested restore runbook, read replica for history traffic.
- [ ] CD: GitHub Actions OIDC → AWS (no long-lived keys), push images by git SHA, Argo CD or Flux for GitOps, canary or blue/green for the gateway.

## 3. Reliability

- [ ] SLOs: availability 99.9% for the API and WebSocket; freshness p99 < 1 s. Burn-rate alerts.
- [ ] Load test with k6 (REST) plus a WebSocket soak (target sockets per pod, then set HPA limits).
- [ ] Chaos drills: kill an aggregator mid-minute (candles must match), broker failover, DB failover.
- [ ] Runbooks: vendor outage, consumer lag, DLQ growth, certificate expiry.
- [ ] Market-calendar awareness (holidays, half days, pre/post market) for UI and alerting.

## 4. Security (see [SECURITY.md](SECURITY.md))

- [ ] Pin Actions to SHAs, cosign image signing + Kyverno verification, SBOM per release.
- [ ] Commit `packages.lock.json` files and switch CI to `dotnet restore --locked-mode`.
- [ ] Third-party pentest; `security.txt`; bug-bounty program after GA.
- [ ] Cognito: enforce MFA option, advanced security features, password policy, account recovery.

## 5. Product features commonly expected next

- Multiple timeframes in the UI (5m/15m/1h/1D from continuous aggregates)
- Watchlists and alerts per user (needs a user-data service and DB)
- Subscription billing (Stripe) with entitlements enforced in the gateway (`scope` per plan)
- Mobile: the same SignalR contract works from React Native, Swift, and Kotlin clients
- MessagePack SignalR protocol to cut bandwidth by about 30–50% at high connection counts

## 6. Cost guardrails

- Rough monthly figures to start: EKS control plane, 3 small MSK brokers, a managed Timescale instance, NAT gateways, and CloudFront. Expect low thousands of USD/month for a production-grade HA footprint before significant traffic. Price it with the AWS calculator for your region.
- Use spot nodes for aggregation and ingestion with PDBs, Graviton (arm64) images, and compression policies on hypertables.
