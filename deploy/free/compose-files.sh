#!/usr/bin/env bash
# Prints the compose -f arguments for this server: adds the small profile on servers with < 9 GB RAM.
cd "$(dirname "$0")/../.."
files="-f docker-compose.yml -f deploy/free/docker-compose.prod.yml"
mem_kb=$(awk '/MemTotal/ {print $2}' /proc/meminfo 2>/dev/null || echo 99999999)
if [ "${mem_kb:-0}" -lt 9000000 ]; then files="$files -f deploy/free/docker-compose.small.yml"; fi
echo "$files"
