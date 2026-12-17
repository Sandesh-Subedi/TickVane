# Run TickVane for $0 (Oracle Cloud Always Free)

> **Your setup:** dashboard on GitHub Pages → https://sandesh-subedi.github.io/TickVane/ · backend at **https://tickvane.duckdns.org** (DuckDNS subdomain already created; point it at the server IP in step 3). The dashboard is also served by the server itself at the DuckDNS address.

Everything runs on one free ARM server: Kafka, TimescaleDB, the three .NET services, the dashboard, Keycloak (sign-in), and Caddy (automatic HTTPS). Your monthly cost is **$0**.

```
Internet ──443──► Caddy ─┬─ /            → web (dashboard)
                         ├─ /api, /hubs  → gateway ── TimescaleDB
                         └─ /auth        → Keycloak     ▲
                 ingestion ──► Kafka ──► aggregation ───┘
```

**Capacity:** a 2-core / 12 GB server comfortably serves thousands of concurrent dashboard users. When you outgrow it, move to the AWS setup in `infra/terraform` (paid).

## Steps (about 45 minutes, once)

### 1. Free domain (2 min)
1. Go to **duckdns.org** and sign in with GitHub.
2. Create a subdomain, e.g. `tickvane` → you get `tickvane.duckdns.org`. Leave the page open; you'll paste the server IP there in step 3.

### 2. Oracle Cloud account (10 min)
1. Sign up at **oracle.com/cloud/free**. A card is required for identity verification; Always Free resources are not charged. **Do not** click "Upgrade to Pay As You Go".
2. Pick a **home region** close to you (it can't be changed later). If one region shows "out of capacity" for ARM, try again later or pick another region at signup.

### 3. Create the server (10 min)
1. Console → **Compute → Instances → Create instance**.
2. **Image:** Canonical Ubuntu 24.04. **Shape:** Ampere → `VM.Standard.A1.Flex` → **2 OCPU, 12 GB** (stay within the Always Free limit shown in your console). If every availability domain says *Out of capacity*, use **1 OCPU, 6 GB**: the installer detects the smaller server and applies `docker-compose.small.yml` (≈4 GB of limits) automatically. Resize up later from the console; nothing to reinstall.
3. **Networking:** keep "Create new VCN" and **assign a public IPv4 address**.
4. **SSH keys:** "Generate a key pair for me" → **download the private key** (keep it safe).
5. Create. Copy the **public IP** when it's running, then paste it into DuckDNS (step 1) and click *update ip*.
6. **Open the firewall:** Instance → Subnet → Security List → *Add Ingress Rules*: source `0.0.0.0/0`, TCP, destination ports **80,443**.

### 4. Install TickVane (15 min, mostly waiting)
On your Mac:
```bash
chmod 600 ~/Downloads/ssh-key-*.key
ssh -i ~/Downloads/ssh-key-*.key ubuntu@<PUBLIC_IP>
```
On the server:
```bash
git clone https://github.com/Sandesh-Subedi/TickVane.git && cd TickVane
./deploy/free/install.sh      # first run installs Docker, then asks you to log out/in
exit                          # log out, ssh back in, then:
cd TickVane && ./deploy/free/install.sh
```
It asks for your domain, an email, and optionally your Alpaca key and secret (typed hidden, stored only in `.env` on the server). Then open **https://sandesh-subedi.github.io/TickVane/** (or https://tickvane.duckdns.org), click *Register*, and you're in.

### 5. Turn on auto-deploy (2 min, optional but recommended)
On the server:
```bash
cd ~/TickVane && ./deploy/free/enable-auto-deploy.sh
```
Copy the printed values into GitHub → Settings → Secrets and variables → Actions (3 secrets + the
`FREE_DEPLOY_ENABLED=true` variable). From then on, every merge to `main` that passes CI redeploys the
server automatically ("Deploy (free server)" workflow). The key it creates can **only** run the update
script on your server: no shell, no tunnels.

## Day-2 operations

| Task | Command (on the server, in `~/TickVane`) |
|---|---|
| Deploy the latest `main` | `./deploy/free/update.sh` |
| Status / logs | `docker compose -f docker-compose.yml -f deploy/free/docker-compose.prod.yml ps` / `… logs -f gateway` |
| Backups | Automatic nightly `pg_dumpall` to `~/backups` (14 days). Copy them off the server now and then: `scp -i key ubuntu@IP:backups/* .` |
| Keycloak admin console | Not public by design. From your Mac: `ssh -i key -L 8081:localhost:8081 ubuntu@IP`, then open http://localhost:8081/auth/admin (user `admin`, password = `KEYCLOAK_ADMIN_PASSWORD` in the server's `.env`). |
| Switch to real prices later | Edit `.env` (`INGESTION__SOURCE=Alpaca`, key and secret), then `./deploy/free/update.sh` |

## Free-tier gotchas
- **Idle reclaim:** Oracle may reclaim Always Free instances that sit idle for long periods. A live market-data stream keeps CPU busy, but check your console email notices.
- **"Out of capacity"** when creating an ARM instance is common in popular regions; retry at a different time.
- **Market-data licensing** still applies when you show real Alpaca prices to other people (see `docs/PRODUCTION_READINESS.md`).
