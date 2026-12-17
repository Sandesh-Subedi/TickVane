#!/usr/bin/env bash
# Renders the Kubernetes manifests for one environment.
#   deploy/render.sh <staging|production>  > rendered.yaml
# Placeholders like ${OIDC_ISSUER} are filled from environment variables (GitHub Environment variables in CD).
# Only the variables listed below are substituted, so other "$" strings in the manifests are left alone.
set -euo pipefail

overlay="${1:?usage: render.sh <staging|production>}"
root="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

vars='${ENV} ${AWS_REGION} ${ECR_REGISTRY} ${IMAGE_TAG} ${KAFKA_BOOTSTRAP} ${OIDC_ISSUER} ${OIDC_CLIENT_ID} ${OIDC_SCOPE} ${APP_ORIGIN} ${API_HOST} ${API_CERT_ARN} ${API_WAF_ARN} ${GITHUB_REPOSITORY}'
for v in $vars; do
  name="${v//[\$\{\}]/}"
  if [[ -z "${!name:-}" ]]; then
    echo "render.sh: required variable $name is not set" >&2
    exit 1
  fi
done

mkdir -p "$work/deploy" "$work/db"
cp -r "$root/deploy/k8s" "$work/deploy/k8s"
cp -r "$root/db/migrations" "$work/db/migrations"
find "$work/deploy/k8s" -name '*.yaml' -print0 | while IFS= read -r -d '' f; do
  envsubst "$vars" < "$f" > "$f.tmp" && mv "$f.tmp" "$f"
done

kubectl kustomize --load-restrictor=LoadRestrictionsNone "$work/deploy/k8s/overlays/$overlay"
