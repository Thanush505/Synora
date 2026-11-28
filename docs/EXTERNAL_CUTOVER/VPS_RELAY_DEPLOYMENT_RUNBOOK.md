# Synora — Linux VPS Relay Deployment Runbook (`EXT-03`)

## 1. Minimum VPS Requirements
- **OS:** Ubuntu `24.04 LTS` or Debian `12` (`x86_64` or `arm64`).
- **Resources:** `1 vCPU`, `512 MB–1 GB RAM`, `10 GB` SSD, static public IPv4/IPv6.
- **DNS:** `A`/`AAAA` record `relay.<yourdomain>` pointing to VPS public IP.
- **Firewall (`ufw`):** Allow only `OpenSSH`, `80/tcp`, `443/tcp`, `443/udp`. Never expose port `5080`.

## 2. Option A — Docker Compose Deployment (Recommended)
1. Install Docker Engine + Compose plugin on the VPS and copy `relay/deploy/` (or clone repo).
2. Prepare production files on the VPS (**never commit**):
   - Copy `relay/deploy/Caddyfile.docker.example` → `relay/deploy/Caddyfile` (uses `reverse_proxy synora-relay:5080`) and replace `relay.yourdomain.example` with your real hostname.
   - Copy `relay/deploy/.env.example` → `relay/deploy/synora-relay.env`, fill in `AllowedHosts`, `TeamId`, `KeyId`, `BundleId`, `UseSandbox`, and `PrivateKeyPath`.
   - Place `AuthKey_<KEYID>.p8` in `relay/deploy/secrets/` (`chmod 640`).
3. Start stack (pins Caddy to `172.30.240.2` on isolated `/28` bridge network with `Relay__TrustedProxyCidrs=172.30.240.2/32`, `ForwardLimit = 1`, and built-in `--healthcheck`):
   ```bash
   cd relay/deploy
   docker compose -f docker-compose.production.yml up -d --build
   ```

## 3. Option B — Bare-Metal `systemd` + `Caddy`
Follow [`../P4.5-P4.7/DEPLOYMENT_AND_OPERATIONS_GUIDE.md`](../P4.5-P4.7/DEPLOYMENT_AND_OPERATIONS_GUIDE.md) using `Synora.Relay_0.2.0_deploy_bundle.zip`, `Caddyfile.example` (`127.0.0.1:5080`), and `synora-relay.service`.

## 4. Cutover Verification & Rollback
- From Windows 11, run:
  ```powershell
  .\scripts\verify-public-relay.ps1 -RelayUrl "https://relay.<yourdomain>" -ExpectedApnsEnvironment "sandbox"
  ```
- **Backup:** Back up `/var/lib/synora-relay/relay-state.json` (or Docker `relay_data` volume) daily.
- **Rollback:** Stop container/service (`docker compose down` or `systemctl stop synora-relay`), restore prior `relay-state.json` backup if needed, and re-deploy previous release tag.
