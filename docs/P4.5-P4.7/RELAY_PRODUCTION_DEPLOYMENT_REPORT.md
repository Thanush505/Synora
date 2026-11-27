# Synora — Relay Production Deployment Report (P4.5)

## 1. Deployment Scope & Honest Status
- **Production Relay Binary & Configuration Readiness:** **Verified** (`dotnet publish -c Release` succeeds; out-of-process `ASPNETCORE_ENVIRONMENT=Production` server verified over CA-checked local TLS 1.2/1.3 and reverse-proxy `X-Forwarded-Proto: https`).
- **Public Internet Hosting & Public CA Domain (`relay.<domain>`):** **Blocked / Deferred to User Infrastructure** — no public VPS, DNS zone, or cloud account credentials exist in this Windows 11 workspace, and external account/infrastructure provisioning is intentionally not performed without user-supplied hosting.
- **Live Apple APNs Credentials (`.p8`, `TeamId`, `KeyId`):** **Blocked** — not present in environment variables or workspace (`ENV_Relay__Apns__*_SET=False`); validated locally using an ephemeral in-memory/temp NIST P-256 PKCS#8 key deleted immediately after test execution.

---

## 2. Relay Architecture & Production Hardening Performed in P4.5

| Area | Inspection Finding | P4.5 Engineering Resolution |
|---|---|---|
| **Reverse-Proxy TLS (`UseForwardedHeaders`)** | `Program.cs` enforced `context.Request.IsHttps` (`HTTP 426`) without `ForwardedHeadersMiddleware`, which would cause 100% of requests behind Caddy/Nginx (`http://127.0.0.1:5080`) to fail with `HTTP 426`. | Configured `ForwardedHeadersOptions` (`XForwardedFor | XForwardedProto`, restricted to default loopback `KnownProxies`) and added `app.UseForwardedHeaders()` ahead of HTTPS enforcement and rate limiting. |
| **Per-IP Rate Limiting** | Fixed-window rate limiters (`register` `10/min`, `pairing` `15/min`, `ingest` `120/min`) shared a single global bucket across all callers. | Partitioned all three policies by `RemoteIpAddress` (with `"local"` fallback for in-memory `TestServer`). |
| **`AllowedHosts` Production Outage Prevention** | `appsettings.Production.json` set `"AllowedHosts": "relay.yourdomain.example"`, while `.env.example` omitted `AllowedHosts`, risking `HTTP 400 Invalid Hostname` on custom domains. | Added `AllowedHosts=relay.yourdomain.example` to `relay/deploy/.env.example` and documented it in deployment guides. |
| **Systemd Sandboxing & Resource Limits** | `synora-relay.service` lacked filesystem isolation, `UMask=0077`, and memory/CPU bounds. | Hardened `synora-relay.service` with `UMask=0077`, `NoNewPrivileges=true`, `ProtectSystem=strict`, `ProtectHome=true`, `PrivateTmp=true`, `ReadWritePaths=/var/lib/synora-relay`, `ReadOnlyPaths=/etc/synora-relay`, `MemoryMax=256M`, and `CPUQuota=50%`. |
| **Caddy TLS & Container Deployment** | `Caddyfile.example` lacked explicit TLS 1.2/1.3, HSTS/security headers, body limits, and `/health` probing; no container deployment existed. | Hardened `Caddyfile.example` and added multi-stage non-root `relay/deploy/Dockerfile` + `relay/deploy/docker-compose.production.yml`. |

---

## 3. Live Out-of-Process Production Relay Verification Results

Executed against the `Release`-published `Synora.Relay.dll` running in `ASPNETCORE_ENVIRONMENT=Production` (`AllowInsecureHttpForDevelopment=false`):

- **Plaintext HTTP Rejection (`http://127.0.0.1:18892/health`):** Returned **`HTTP 426 Upgrade Required`** (`E2E_PLAINTEXT_HTTP_STATUS=426`).
- **Loopback Reverse-Proxy HTTPS (`X-Forwarded-Proto: https`):** Returned **`HTTP 200 OK`**:
  `{"status":"healthy","service":"Synora.Relay","protocolVersion":"1","downstreamProvider":"APNs","apnsConfigured":true}`
- **Direct CA-Verified TLS (`curl --cacert` against `https://localhost:18893/health`):** Returned **`HTTP 200 OK`** with `"apnsConfigured": true`.
- **Process Restart & State Persistence:** Terminated and restarted `Synora.Relay.dll`; `GET /api/v1/devices/paired` confirmed `isPaired: true` (`PEER=iPhone-15-Test`) persisted cleanly via `relay-state.json`.
