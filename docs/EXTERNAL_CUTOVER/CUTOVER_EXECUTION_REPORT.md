# Synora — External Cutover Execution Report (`v0.2.0`)

## 1. Cutover Decision
**C. EXTERNAL CUTOVER PREPARED — BLOCKED**

All preparation, deployment hardening, scripts, runbooks, checklists, and local Windows/Relay regression checks are complete and verified. Actual external cutover execution (Phases 5–9) remains blocked until a macOS workstation, paid Apple Developer account + `.p8` key, and a user-owned Linux VPS + DNS domain are available.

---

## 2. Deployment & Script Defects Fixed During Cutover Audit
1. **Docker Compose Reverse Proxy Target (`Caddyfile.docker.example`):** `Caddyfile.example` targeted `127.0.0.1:5080`, which fails inside a separate `caddy` container in `docker-compose.production.yml`. Created `relay/deploy/Caddyfile.docker.example` targeting `synora-relay:5080` and removed active `health_uri` probing (which lacked `X-Forwarded-Proto: https` and caused `HTTP 426` upstream marking).
2. **Pinned Docker Proxy Trust (`Synora.Relay/Program.cs` & `docker-compose.production.yml`):** Added `Relay:TrustedProxyCidrs` (`ForwardLimit = 1`) and pinned the Caddy container to static IP `172.30.240.2` on an isolated `/28` bridge subnet (`Relay__TrustedProxyCidrs=172.30.240.2/32`) so only the exact Caddy reverse proxy is trusted for `X-Forwarded-Proto: https` while untrusted plaintext HTTP remains blocked (`HTTP 426`). Removed `appsettings.Development.json` from the Dockerfile and production Relay deploy bundle.
3. **Plaintext HTTP Rejection Verification (`scripts/verify-public-relay.ps1`):** Added check confirming `http://<host>/health` never returns `HTTP 200` over cleartext.

---

## 3. Regression & Artifact Integrity (Re-Verified)
- `Synora.Tests`: **98/98 passed** (`358 ms`).
- `Synora.Relay.Tests`: **22/22 passed** (`2 s`).
- `Synora_0.2.0.0_x64.msix`: `66,286,877` bytes, SHA-256 `76b9f7857df8dc42aa824fdf133175f5ac54fb1da3a034b585231e46c3fc86a0`.
- `Synora.Relay_0.2.0_deploy_bundle.zip`: `141,103` bytes, SHA-256 `f0578544b4b4971f3dca02a6455e6097c010c6e1429e11e600a17b4dff036510`.
- Secret scan: **`SECRET_SCAN_HITS=0`**.
- Git tag `v0.2.0`: **Not created** (held per Phase 12 policy until external gates pass).
