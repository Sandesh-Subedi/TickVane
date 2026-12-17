# ADR-0005: AWS as the cloud, Amazon Cognito as the identity provider (behind standard OIDC)

**Status:** Accepted

## Decision
- **Cloud: AWS.** EKS for compute, MSK for Kafka, Timescale Cloud (runs on AWS, same region) or self-managed TimescaleDB on EC2, S3 + CloudFront for the SPA, ACM/WAF/Shield at the edge, Secrets Manager for secrets.
- **Identity: Amazon Cognito** in production, chosen for low cost per monthly active user at scale, native AWS integration, and hosted MFA and social login. Keycloak or the dev token is used locally.
- The code depends only on **OIDC/JWT**. Switching to Auth0, Okta, or Entra ID means changing `Auth:Authority`, `Auth:ValidClientIds` and `Auth:RequiredScope`, with no code changes.

## Rationale
Large tech companies build identity in-house because they have dedicated identity teams. The equivalent decision for a startup is to **never build auth yourself**: buy a managed IdP and keep the integration standards-based so you can't get locked in.

## Consequences
Cognito access tokens have no `aud` claim; the gateway validates `client_id` against an allow-list instead. Cognito custom scopes are prefixed with the resource server id.
