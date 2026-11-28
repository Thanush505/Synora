# Synora Relay Deployment Guide (`v0.2.0`)

> For complete `systemd`, `Caddy`, `Docker Compose`, firewall, monitoring, and disaster-recovery operations, see [DEPLOYMENT_AND_OPERATIONS_GUIDE.md](P4.5-P4.7/DEPLOYMENT_AND_OPERATIONS_GUIDE.md) and [PUBLIC_RELAY_DEPLOYMENT_REPORT.md](EXTERNAL_BRINGUP/PUBLIC_RELAY_DEPLOYMENT_REPORT.md).

## Recommended Production Architecture
Run `Synora.Relay` (`ASP.NET Core .NET 10`) bound to loopback `127.0.0.1:5080` (or an internal Docker network) behind an automatic-HTTPS reverse proxy (**Caddy** or **Nginx**) exposing only `80`/`443`. `Synora.Relay` processes `X-Forwarded-Proto` / `X-Forwarded-For` from loopback proxies (`UseForwardedHeaders`) and rejects direct plaintext HTTP in non-development environments with `HTTP 426 Upgrade Required`.

## Deployment Artifacts (`relay/deploy/`)
- `appsettings.Production.json` — Production defaults (`AllowInsecureHttpForDevelopment: false`, `DeliveryProvider: "APNs"`).
- `.env.example` — Environment template including `AllowedHosts`, `TeamId`, `KeyId`, `BundleId`, `UseSandbox` (`true` for Xcode `Debug` builds, `false` for TestFlight/Release), and `PrivateKeyPath`.
- `Caddyfile.example` / `Caddyfile.docker.example` — Hardened Let's Encrypt TLS 1.2/1.3 reverse proxy (`127.0.0.1:5080` for bare-metal, `synora-relay:5080` for Docker Compose).
- `synora-relay.service` — Sandboxed `systemd` service (`UMask=0077`, `ProtectSystem=strict`, `MemoryMax=256M`, `CPUQuota=50%`).
- `Dockerfile` & `docker-compose.production.yml` — Multi-stage non-root `.NET 10` container (`--healthcheck`, `Relay__TrustedProxyCidrs`) + Caddy TLS stack.

## Automated Cutover Verification (From Windows)
```powershell
.\scripts\verify-public-relay.ps1 -RelayUrl "https://relay.yourdomain.example" -ExpectedApnsEnvironment "sandbox"
```
