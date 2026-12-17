# Infrastructure (Terraform, AWS)

```
bootstrap/        one-time per account: encrypted, versioned S3 bucket for state (S3-native locking)
modules/
  network/        VPC, 3 AZs, public/private/DB subnets, NAT, flow logs
  eks/            EKS (Graviton, IMDSv2, private endpoint, Pod Identity, access entries)
  msk/            Amazon MSK: 3 brokers, TLS, KMS, SASL/SCRAM, RF=3 / min ISR=2
  timescale/      Timescale Cloud service + VPC peering + app DB passwords
  cognito/        User pool, PKCE SPA client, API resource server + scope
  ecr/            Immutable, scanned registries
  edge/           S3 + CloudFront (OAC, security headers) + WAF (CloudFront and API)
  secrets/        Secrets Manager entries consumed by External Secrets
  github_oidc/    Keyless deploy role for GitHub Actions, pinned to repo + environment
  addons/         Helm: AWS LB Controller, External Secrets, metrics-server, Kyverno, OTel Collector
  stack/          Composes everything for one environment
envs/staging, envs/prod   Thin roots with backend, providers and sizing
```

## First-time setup (about an hour, mostly waiting on AWS)

1. **AWS accounts:** use AWS Organizations with separate staging and prod accounts. Sign in with IAM Identity Center (SSO), not IAM users.
2. **Domain and certificate:** register the domain in Route 53. Request an ACM certificate **in us-east-1** for `app.<domain>` and `api.<domain>`.
3. **Timescale Cloud:** create a project and an API key. Then:
   `export TIMESCALE_PROJECT_ID=... TIMESCALE_ACCESS_KEY=... TIMESCALE_SECRET_KEY=...`
4. **Bootstrap state:**
   ```bash
   cd bootstrap && terraform init && terraform apply -var="account_alias=marketintel-staging"
   ```
5. **Apply the environment:**
   ```bash
   cd ../envs/staging
   cp terraform.tfvars.example terraform.tfvars   # edit domains, cert ARN, your SSO admin role
   terraform init -backend-config="bucket=<state_bucket from step 4>"
   terraform plan -out tfplan && terraform apply tfplan
   ```
6. **Put the Alpaca key in Secrets Manager.** It never goes through Terraform:
   ```bash
   aws secretsmanager put-secret-value --secret-id marketintel/staging/alpaca \
     --secret-string '{"key_id":"...","secret_key":"..."}'
   ```
7. **DNS:** point `app.<domain>` (CNAME/alias) at the `cloudfront_domain` output, and `api.<domain>` at the ALB created by the gateway Ingress after the first deploy.
8. **GitHub:** create Environments `staging` and `production` (add required reviewers on production). Copy the outputs into each environment's **variables**: `AWS_DEPLOY_ROLE_ARN`, `AWS_REGION`, `EKS_CLUSTER`, `ECR_REGISTRY`, `SPA_BUCKET`, `CLOUDFRONT_DISTRIBUTION_ID`, `OIDC_ISSUER`, `OIDC_CLIENT_ID`, `OIDC_SCOPE`, `API_BASE_URL`, `APP_ORIGIN`, `API_WAF_ARN`, `KAFKA_BOOTSTRAP`. No AWS keys are stored in GitHub.

From then on, merging to `main` deploys to staging automatically, and a release tag (`v*`) deploys to production after approval.

## Notes

- **Region:** the CloudFront-scoped WAF and certificate must be in `us-east-1`. Keeping the whole stack there is simplest. For another region, add a `us-east-1` provider alias to the `edge` module.
- **Provider versions** are constrained with `~>`. Commit `.terraform.lock.hcl` after the first `init`.
- **Cost:** staging runs a single NAT gateway, no DB HA replica, and a t3 MSK broker size. Prod runs NAT per AZ, an HA database replica, and Cognito Plus.
