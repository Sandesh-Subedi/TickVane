#!/usr/bin/env bash
# Run ONCE on the server to let GitHub Actions redeploy TickVane after every merge to main.
#   ./deploy/free/enable-auto-deploy.sh
#
# Security model: creates a dedicated SSH key whose ONLY permitted action on this server is running
# deploy/free/update.sh (forced command; no shell, no port/agent forwarding, no PTY). Even if the key
# leaked from GitHub, it could only redeploy the latest main branch.
set -euo pipefail
cd "$(dirname "$0")/../.."
REPO_DIR="$PWD"
KEY="$HOME/.ssh/tickvane_github_deploy"

mkdir -p "$HOME/.ssh" && chmod 700 "$HOME/.ssh"
if [[ ! -f "$KEY" ]]; then
  ssh-keygen -t ed25519 -N "" -C "github-actions-tickvane-deploy" -f "$KEY" >/dev/null
fi

RESTRICTED="command=\"cd $REPO_DIR && ./deploy/free/update.sh\",no-port-forwarding,no-agent-forwarding,no-X11-forwarding,no-pty $(cat "$KEY.pub")"
touch "$HOME/.ssh/authorized_keys" && chmod 600 "$HOME/.ssh/authorized_keys"
grep -v "github-actions-tickvane-deploy" "$HOME/.ssh/authorized_keys" > "$HOME/.ssh/authorized_keys.tmp" || true
echo "$RESTRICTED" >> "$HOME/.ssh/authorized_keys.tmp"
mv "$HOME/.ssh/authorized_keys.tmp" "$HOME/.ssh/authorized_keys"

HOST=$(curl -fsS https://ifconfig.me 2>/dev/null || hostname -I | awk '{print $1}')
cat <<EOF

=====================================================================================
 Add these in GitHub: repo → Settings → Secrets and variables → Actions
=====================================================================================
 Secrets (New repository secret):
   FREE_SERVER_HOST       $HOST
   FREE_SERVER_HOST_KEY   (the line below, pins this server's identity)
$(ssh-keyscan -t ed25519 localhost 2>/dev/null | sed "s/^localhost/$HOST/")
   FREE_SERVER_SSH_KEY    (everything between the BEGIN/END lines below, inclusive)
$(cat "$KEY")

 Variables tab (New repository variable):
   FREE_DEPLOY_ENABLED    true
=====================================================================================
 Then delete this output from your terminal history: clear && history -c
EOF
