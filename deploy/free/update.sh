#!/usr/bin/env bash
# Pulls the latest main and redeploys with zero manual steps. Data volumes are kept.
#   ./deploy/free/update.sh
set -euo pipefail
cd "$(dirname "$0")/../.."
git pull --ff-only
docker compose -f docker-compose.yml -f deploy/free/docker-compose.prod.yml up -d --build --remove-orphans
docker image prune -f >/dev/null
echo "Updated to $(git rev-parse --short HEAD)"
