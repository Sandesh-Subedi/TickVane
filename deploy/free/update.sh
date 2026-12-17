#!/usr/bin/env bash
# Pulls the latest main and redeploys with zero manual steps. Data volumes are kept.
#   ./deploy/free/update.sh
set -euo pipefail
cd "$(dirname "$0")/../.."
git pull --ff-only
# shellcheck disable=SC2046
docker compose $(./deploy/free/compose-files.sh) up -d --build --remove-orphans
docker image prune -f >/dev/null
echo "Updated to $(git rev-parse --short HEAD)"
