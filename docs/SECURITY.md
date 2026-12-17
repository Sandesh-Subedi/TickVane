# Threat model and security controls

Method: STRIDE over the data-flow diagram in [ARCHITECTURE.md](ARCHITECTURE.md). Assets, in priority order: vendor API credentials, user accounts and tokens, platform availability, data integrity (prices users trade on), and the data license (redistribution terms).

## Trust boundaries

1. Internet → ALB/WAF → Gateway (untrusted users)
2. Vendor WebSocket → Ingestion (semi-trusted, malformed data expected)
3. Service ↔ Kafka / TimescaleDB (internal; authenticated, TLS)
4. CI/CD → container registry → cluster (supply chain)

## STRIDE

| Threat | Example | Controls in this repo |
|---|---|---|
| **S**poofing | Forged JWT, stolen token | OIDC with JWKS key rotation; issuer, audience/client_id, lifetime and signature validated; 30 s clock skew; dev HMAC mode **refuses to start outside Development** (`Production_refuses_dev_auth` test) |
| **T**ampering | Malicious vendor frame, SQL injection, corrupt bars | `Symbol` value type is the single validation boundary (regex with timeout); parser checks JSON kinds and caps frame size at 4 MiB; all SQL is parameterized; DB `CHECK` constraints; Kafka TLS + SASL/SCRAM in production (enforced at startup) |
| **R**epudiation | "I never called that" | Structured logs with trace ids; ALB access logs to S3 (enable in Terraform); CloudTrail |
| **I**nformation disclosure | Stack traces, secrets in logs, token in URLs | ProblemDetails only; health endpoints return status only; secrets from AWS Secrets Manager via External Secrets; `.env` git-ignored and gitleaks in CI; SignalR query-string token accepted only on `/hubs/*` (**configure ALB/CloudFront to not log query strings**); tokens kept in browser memory, not localStorage |
| **D**enial of service | Connection floods, huge requests, subscribe spam | AWS WAF + Shield at the edge; per-user token-bucket rate limiting; Kestrel body/header limits; SignalR 8 KB message cap, one parallel invocation, max 50 symbols per connection; bounded channels and history range/limit caps; HPA |
| **E**levation of privilege | Container breakout, DB over-privilege | Restricted Pod Security Standard, non-root, read-only root FS, all capabilities dropped, seccomp, no SA token mounted; default-deny NetworkPolicies; separate DB roles (writer: INSERT/UPDATE on two tables; reader: SELECT) |

## Supply chain

- Central package versions, NuGet audit on restore, Dependabot for NuGet/npm/Docker/Actions.
- CodeQL (`security-extended`) for C# and TypeScript; Trivy image scan blocks fixable HIGH/CRITICAL.
- **Before launch:** pin GitHub Actions to commit SHAs; sign images (cosign) and verify on admission (Kyverno); generate an SBOM (`syft`) per release; commit `packages.lock.json` and use `--locked-mode`.

## Application security checklist (OWASP ASVS L2 highlights)

- [x] Authentication on every endpoint by default (fallback policy); explicit opt-out for health only
- [x] Scope-based authorization (`market-data.read`)
- [x] CORS allow-list, no wildcard with credentials
- [x] Security headers (CSP, X-Frame-Options, nosniff, Referrer-Policy, HSTS in prod)
- [x] Input validation at trust boundaries; output encoding by React
- [x] No secrets in code, images or logs
- [ ] Penetration test by a third party before GA
- [ ] Bug bounty / `security.txt`
- [ ] Data-protection review (GDPR/CCPA) for user accounts — handled by the IdP, but document it

## Reporting a vulnerability

See [/SECURITY.md](../SECURITY.md).
