# Changelog

All notable changes are recorded here, newest first. Each entry is one feature branch merged into `main`
(merge commits carry the full notes: summary, details, how to test, risks).

## [Unreleased]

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
