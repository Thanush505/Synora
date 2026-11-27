# Synora P4.8 — Final Security Release Review (`v0.2.0`)

## 1. P4.8 Release Security Audit Findings & Resolutions

| ID | Severity | Area | Finding | Resolution in P4.8 | Status |
|---|---|---|---|---|---|
| **SEC-REL-01** | **Medium** | Git Exclusion Rules (`.gitignore`) | `.gitignore` excluded `*.p8` and `*.dpapi` but did **not** exclude `.env`, `*.env`, `*.pem`, `*.key`, `*.crt`, `relay/deploy/secrets/`, or `release/**/artifacts/`, creating a risk of staging real production `.env` secrets or binary artifacts once Git is initialized. | Hardened `.gitignore` to exclude `.env`, `*.env` (preserving `!.env.example`), `*.pem`, `*.key`, `*.crt`, `*.corrupt`, `*.tmp`, `relay/deploy/secrets/`, and binary package outputs before initializing Git. | **Fixed & Verified** |
| **VER-REL-01** | **Low** | Client Identification (`AppMetadata.cs`, `NtfyDeliveryService.cs`) | Unpackaged fallback version in `AppMetadata.cs` and outbound `User-Agent` in `NtfyDeliveryService.cs` still reported `0.1.0`. | Centralized `AppMetadata.ReleaseVersion = "0.2.0"` across `AppMetadata`, `NtfyDeliveryService`, and `RelayDeliveryService`; verified `STALE_0_1_0_HITS=0`. | **Fixed & Verified** |

---

## 2. Comprehensive Security Checklist Summary

- **Secret Scan:** `SECRET_SCAN_HITS=0` across all source, config, script, and template files; `0` `.p8`, `.dpapi`, or real `.env` files in workspace.
- **Dependency Vulnerabilities:** `dotnet list package --vulnerable` executed across `Synora`, `Synora.Tests`, `Synora.Relay`, and `Synora.Relay.Tests` → **0 vulnerable NuGet packages**; `ios/` uses **0 third-party Swift packages** (Apple SDK frameworks only).
- **Credential Protection at Rest:**
  - Windows: User-scoped DPAPI (`LOCAL=user`) in `NtfyCredentialStore` and `RelayCredentialStore`; plaintext byte arrays zeroed via `Array.Clear` in `finally` blocks.
  - Relay: Raw Bearer tokens, pairing tokens, and manual codes never stored — only lowercase SHA-256 hex digests in `relay-state.json` (`UMask=0077` in `systemd`).
  - iOS: `KeychainCredentialStore` (`kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly`); `FileInboxStore` uses `.completeFileProtectionUntilFirstUserAuthentication`.
- **Transport & Redirect Protection:**
  - Relay enforces HTTPS (`HTTP 426 Upgrade Required`) outside Development and trusts `X-Forwarded-Proto` only from loopback reverse proxies (`UseForwardedHeaders`).
  - Windows (`SocketsHttpHandler.AllowAutoRedirect = false`), Relay APNs client (`AllowAutoRedirect = false`), and iOS (`RedirectBlockingDelegate`) all block HTTP redirects to prevent `Authorization` header leakage.
- **Pairing, Scope, Rate Limiting & Revocation:**
  - 256-bit single-use QR pairing token, 5-minute TTL, 5-attempt brute-force lockout, constant-time hash comparison (`CryptographicOperations.FixedTimeEquals`), per-IP fixed-window rate limits (`10/min` register, `15/min` pairing, `120/min` ingest), strict `windows:publish` vs `ios:read` scope enforcement, immediate revocation/rotation invalidation, and automatic revocation of displaced iOS peers on re-pair (`SEC-P4-01`).
- **Logging & Diagnostic Privacy:**
  - Verified by automated and live out-of-process checks that notification titles, bodies, ntfy topics, Bearer tokens, pairing codes, and APNs device tokens never appear in Windows logs, tray tooltips, Relay stdout logs, `/health` responses, or `relay-state.json`.

---

## 3. Residual Risks
1. **Single-Host Rate Limiter & File Store:** In-memory per-IP rate limiting and `JsonFileRelayStore` suit single-VPS deployments; public multi-tenant hosting would require database + reverse-proxy WAF rate limiting.
2. **External Cutover Execution:** Public TLS certificate auto-renewal, Linux file permissions (`0640`/`0600` on `.p8` and `.env`), and physical iPhone Keychain/APNs behavior must be verified during external cutover (`release/v0.2.0/EXTERNAL_VALIDATION_CHECKLIST.md`).
