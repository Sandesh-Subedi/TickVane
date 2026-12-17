# Deployment

## Flow

```mermaid
flowchart LR
  PR[Pull request] -->|CI: build, tests, scans, terraform validate, manifest validate| M[merge to main]
  M -->|deploy.yml| S[staging]
  T[tag v1.2.3] -->|deploy.yml + required reviewer| P[production]
```

Every deploy:

1. Assumes the AWS deploy role through **GitHub OIDC**. No AWS keys are stored in GitHub.
2. Builds **arm64** images (cross-compiled, so no emulation), pushes them to ECR tagged with the git SHA, then **signs** them with Sigstore cosign (keyless) and attaches an **SPDX SBOM** attestation.
3. Builds the SPA with the environment's OIDC settings, syncs it to S3 (hashed assets marked immutable), and invalidates `index.html` on CloudFront.
4. Renders the manifests (`deploy/render.sh <overlay>`) from GitHub Environment variables.
5. **Phase 1:** applies namespace, policies, secrets, ConfigMaps, then runs the **Flyway migration Job** and waits for it.
6. **Phase 2:** applies Deployments and waits for each rollout.
7. Smoke-tests `https://<api>/health/ready`. On any failure, it runs `kubectl rollout undo` on every deployment.

In the cluster, Kyverno **rejects any pod whose image wasn't signed by this repository's deploy workflow**, rewrites tags to digests, and enforces resource limits and a read-only root filesystem.

## Releasing to production

```bash
git tag -a v1.0.0 -m "First production release"
git push origin v1.0.0
```

Approve the run in **Actions → Deploy → Review deployments**.

## Rolling back

- **Fast:** re-run the Deploy workflow for the previous tag (Actions → Deploy → the earlier run → *Re-run all jobs*).
- **Emergency:** `kubectl -n marketintel rollout undo deployment/<name>`.
- **Database:** migrations are forward-only. Write a new `V<n+1>__revert_x.sql` rather than editing old ones. Keep schema changes backward compatible for one release (expand → migrate → contract).

## Turning deploys on

The Deploy workflow is skipped until the **repository** variable `DEPLOY_ENABLED` is `true` (Settings → Secrets and variables → Actions → Variables). Set it once AWS and the environment variables below exist.

## GitHub Environment variables

Set these per environment (`staging`, `production`) from the Terraform outputs:

| Variable | From |
|---|---|
| `AWS_DEPLOY_ROLE_ARN` | `deploy_role_arn` |
| `AWS_REGION` | e.g. `us-east-1` |
| `EKS_CLUSTER` | `cluster_name` |
| `ECR_REGISTRY` | `<account>.dkr.ecr.<region>.amazonaws.com` |
| `KAFKA_BOOTSTRAP` | `kafka_bootstrap_brokers` |
| `OIDC_ISSUER`, `OIDC_CLIENT_ID`, `OIDC_SCOPE` | `oidc_issuer`, `oidc_spa_client_id`, `oidc_required_scope` |
| `SPA_BUCKET`, `CLOUDFRONT_DISTRIBUTION_ID` | `spa_bucket`, `cloudfront_distribution_id` |
| `APP_ORIGIN` | `https://app.<domain>` |
| `API_HOST` | `api.<domain>` |
| `API_CERT_ARN` | ACM certificate for the API (regional) |
| `API_WAF_ARN` | `api_waf_arn` |
