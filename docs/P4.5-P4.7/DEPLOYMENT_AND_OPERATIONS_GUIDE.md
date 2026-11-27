# Synora — Relay Deployment & Operations Guide (P4.5–P4.7)

## 1. Production Architecture
```
[Synora Windows 11] ──HTTPS (TLS 1.2/1.3)──┐
                                           ▼
                              [Caddy Reverse Proxy :443]
                                 (Let's Encrypt TLS,
                                  HSTS, 8 KB body limit)
                                           │
                          http://127.0.0.1:5080 (loopback)
                          + X-Forwarded-Proto / X-Forwarded-For
                                           ▼
                              [Synora.Relay (.NET 10)]
                               ├── /var/lib/synora-relay/relay-state.json (0600)
                               └── /etc/synora-relay/AuthKey_XXXXXXXXXX.p8 (0400/0600 ro)
                                           │
                                  HTTP/2 + ES256 JWT
                                           ▼
                            [Apple APNs: api.push.apple.com]
```

---

## 2. Option A — Linux Bare-Metal / VPS (`systemd` + `Caddy`)

### 2.1 Firewall & Port Exposure
Expose **only** TCP `80` (ACME HTTP-01 redirect) and TCP/UDP `443` (HTTPS), plus your administrative SSH port. Never expose port `5080` publicly:
```bash
sudo ufw default deny incoming
sudo ufw default allow outgoing
sudo ufw allow OpenSSH
sudo ufw allow 80/tcp
sudo ufw allow 443/tcp
sudo ufw allow 443/udp
sudo ufw enable
```

### 2.2 Dedicated Service User & Directories
```bash
sudo useradd --system --no-create-home --shell /usr/sbin/nologin synora
sudo mkdir -p /opt/synora-relay /var/lib/synora-relay /etc/synora-relay
sudo chown -R synora:synora /var/lib/synora-relay
sudo chmod 700 /var/lib/synora-relay
```

### 2.3 Publish & Install `Synora.Relay`
```bash
dotnet publish relay/src/Synora.Relay/Synora.Relay.csproj -c Release -o /opt/synora-relay
sudo cp relay/deploy/appsettings.Production.json /opt/synora-relay/appsettings.Production.json
sudo chown -R root:synora /opt/synora-relay
sudo chmod -R 750 /opt/synora-relay
```

### 2.4 Provision Secrets (`/etc/synora-relay/`)
1. Copy your Apple APNs `.p8` key to `/etc/synora-relay/AuthKey_<KEYID>.p8`:
   ```bash
   sudo chown root:synora /etc/synora-relay/AuthKey_<KEYID>.p8
   sudo chmod 640 /etc/synora-relay/AuthKey_<KEYID>.p8
   ```
2. Copy `relay/deploy/.env.example` to `/etc/synora-relay/synora-relay.env`, set `AllowedHosts=<your-domain>`, `Relay__Apns__TeamId`, `Relay__Apns__KeyId`, `Relay__Apns__BundleId`, `Relay__Apns__UseSandbox` (`false` for TestFlight/App Store, `true` for Xcode Debug builds), and `Relay__Apns__PrivateKeyPath`:
   ```bash
   sudo chown root:synora /etc/synora-relay/synora-relay.env
   sudo chmod 640 /etc/synora-relay/synora-relay.env
   ```

### 2.5 Start `systemd` Service & Caddy
```bash
sudo cp relay/deploy/synora-relay.service /etc/systemd/system/synora-relay.service
sudo systemctl daemon-reload
sudo systemctl enable --now synora-relay

sudo cp relay/deploy/Caddyfile.example /etc/caddy/Caddyfile
# Edit /etc/caddy/Caddyfile to replace relay.yourdomain.example with your real DNS A/AAAA hostname
sudo systemctl reload caddy
```

---

## 3. Option B — Docker Compose (`relay/deploy/docker-compose.production.yml`)
1. Place `Caddyfile` (from `Caddyfile.example`), `synora-relay.env` (from `.env.example`), and `./secrets/AuthKey_<KEYID>.p8` in `relay/deploy/` on your server (never commit them).
2. Launch:
   ```bash
   cd relay/deploy
   docker compose -f docker-compose.production.yml up -d --build
   ```

---

## 4. Health Monitoring, Backup & Recovery
- **Health Check:**
  ```bash
  curl -fsS https://relay.yourdomain.example/health
  # Expected: {"status":"healthy","service":"Synora.Relay","protocolVersion":"1","downstreamProvider":"APNs","apnsConfigured":true}
  ```
- **Logs:** `sudo journalctl -u synora-relay -f` (or `docker compose logs -f synora-relay`). Logs contain metadata only (device IDs, session IDs, HTTP status codes) — never tokens or notification content.
- **Backup:** Back up `/var/lib/synora-relay/relay-state.json` daily (encrypted backup). Contains hashed tokens and device pairings only.
- **Disaster / Key Rotation Recovery:**
  - If `relay-state.json` is lost or corrupted, `Synora.Relay` backs up corrupt files to `relay-state.json.corrupt` and initializes a fresh store; click **Reset Relay Config** → **Pair New iPhone** on Windows and **Disconnect & Unpair** → **Pair** on iOS.
  - To rotate the APNs `.p8` key, generate a new key in Apple Developer Portal, update `/etc/synora-relay/AuthKey_<NEWKEYID>.p8` and `Relay__Apns__KeyId`, and run `sudo systemctl restart synora-relay`.
