#!/usr/bin/env bash
# One-command local setup for TickVane.
#   ./setup.sh            first run: creates .env with strong random secrets, then starts everything
#   ./setup.sh --reset    wipes local data (database + Kafka) and starts fresh
#
# Your Alpaca key is the ONLY thing you type yourself: put it in .env (never in chat or git).
set -euo pipefail
cd "$(dirname "$0")"

say()  { printf '\033[1;36m▸ %s\033[0m\n' "$*"; }
warn() { printf '\033[1;33m! %s\033[0m\n' "$*"; }
die()  { printf '\033[1;31m✗ %s\033[0m\n' "$*" >&2; exit 1; }

command -v docker >/dev/null || die "Docker is not installed. Install Docker Desktop: https://www.docker.com/products/docker-desktop/"
docker info >/dev/null 2>&1 || die "Docker is installed but not running. Open Docker Desktop, wait for it to say 'running', then re-run ./setup.sh"
docker compose version >/dev/null 2>&1 || die "Docker Compose v2 is required (it ships with Docker Desktop)."

rand() { LC_ALL=C tr -dc 'A-Za-z0-9' </dev/urandom | head -c "${1:-32}"; }

if [[ "${1:-}" == "--reset" ]]; then
  warn "Deleting local database and Kafka data…"
  docker compose down -v --remove-orphans
fi

if [[ ! -f .env ]]; then
  say "Creating .env with fresh random secrets"
  cp .env.example .env
  # Replace every placeholder secret with a strong random value (portable sed for macOS + Linux).
  sed -i.bak \
    -e "s|^POSTGRES_PASSWORD=.*|POSTGRES_PASSWORD=$(rand 32)|" \
    -e "s|^WRITER_PASSWORD=.*|WRITER_PASSWORD=$(rand 32)|" \
    -e "s|^READER_PASSWORD=.*|READER_PASSWORD=$(rand 32)|" \
    -e "s|^AUTH__DEVSIGNINGKEY=.*|AUTH__DEVSIGNINGKEY=$(rand 64)|" \
    .env && rm -f .env.bak
  chmod 600 .env
else
  say ".env already exists, keeping it"
fi

source_line=$(grep -E '^INGESTION__SOURCE=' .env | cut -d= -f2 || true)
key_line=$(grep -E '^ALPACA__KEYID=' .env | cut -d= -f2 || true)
if [[ "$source_line" == "Alpaca" && -z "$key_line" ]]; then
  die "INGESTION__SOURCE=Alpaca but ALPACA__KEYID is empty. Open .env and paste your Alpaca key + secret."
fi
if [[ "$source_line" != "Alpaca" ]]; then
  warn "Using the built-in SYNTHETIC feed (fake prices). For real prices: edit .env →"
  warn "  INGESTION__SOURCE=Alpaca, ALPACA__KEYID=..., ALPACA__SECRETKEY=...  then run ./setup.sh again"
fi

say "Building and starting (first time takes 5–10 minutes)…"
docker compose up -d --build

say "Waiting for the API to become ready…"
for _ in $(seq 1 90); do
  if curl -fsS http://localhost:8080/health/ready >/dev/null 2>&1; then
    say "TickVane is running → http://localhost:5173"
    say "Logs: docker compose logs -f   ·   Stop: docker compose down"
    command -v open >/dev/null && open http://localhost:5173 || true
    exit 0
  fi
  sleep 5
done
warn "The API did not report ready within 7.5 minutes. Check: docker compose ps && docker compose logs gateway"
exit 1
