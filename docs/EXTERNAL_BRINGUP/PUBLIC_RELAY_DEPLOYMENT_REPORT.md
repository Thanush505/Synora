# Synora — Public Relay Deployment Report (P4.5 / External Bring-Up)

## 1. Public Infrastructure Availability Check
- **VPS / SSH Target:** Not configured (`ENV_PRESENT_SYNORA_VPS_HOST=False`, `~/.ssh/config` absent).
- **Public Domain / DNS:** Not configured (`ENV_PRESENT_SYNORA_DOMAIN=False`, `ENV_PRESENT_SYNORA_RELAY_URL=False`).
- **Cloud CLI Sessions (`flyctl`, `az`, `aws`, `gcloud`, `cloudflared`, `tailscale`):** `NOT_FOUND`.
- **Local Docker Daemon:** Installed CLI (`docker.exe`), daemon not running (`DOCKER_DAEMON_RUNNING=False`).
- **Public Deployment Status:** **Blocked on User VPS & Domain Provisioning** (no public deployment is claimed).

---

## 2. Production Deployment Hardening & Verification Executed Locally
1. **Built-In Container Healthcheck (`BRINGUP-FIX-01`):** Added `--healthcheck` CLI probe in `Synora.Relay/Program.cs` (`GET /health` with `X-Forwarded-Proto: https`) and updated `relay/deploy/Dockerfile` `HEALTHCHECK` to `CMD ["dotnet", "Synora.Relay.dll", "--healthcheck"]`. Verified live: exit code **`0`** when Relay is running, **`1`** when stopped (`HEALTHCHECK_EXIT_WHILE_RUNNING=0`, `HEALTHCHECK_EXIT_WHEN_STOPPED=1`).
2. **APNs Environment Health Field (`BRINGUP-FIX-02`):** Verified `GET /health` in `Production` mode returns:
   `{"status":"healthy","service":"Synora.Relay","protocolVersion":"1","downstreamProvider":"APNs","apnsConfigured":false,"apnsEnvironment":"production"}` (and `"apnsConfigured":true` when `.p8` + `TeamId` + `KeyId` are configured).
3. **Public Cutover Verification Script (`scripts/verify-public-relay.ps1`):** Created secret-free PowerShell verifier checking DNS resolution, public CA TLS 1.2+ handshake (`curl.exe --tlsv1.2` without `-k`), `downstreamProvider == "APNs"`, `apnsConfigured == true`, `apnsEnvironment` match, and `HTTP 401` enforcement on unauthenticated `POST /api/v1/notifications`.

---

## 3. Exact User Cutover Procedure
1. Provision an Ubuntu/Debian VPS and create a DNS `A`/`AAAA` record (e.g., `relay.<yourdomain>`).
2. Deploy `Synora.Relay` + `Caddy` following [`../P4.5-P4.7/DEPLOYMENT_AND_OPERATIONS_GUIDE.md`](../P4.5-P4.7/DEPLOYMENT_AND_OPERATIONS_GUIDE.md).
3. From your Windows 11 PC, run:
   ```powershell
   .\scripts\verify-public-relay.ps1 -RelayUrl "https://relay.<yourdomain>" -ExpectedApnsEnvironment "sandbox"
   ```
