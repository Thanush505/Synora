# Synora — Phase 5 Beta Security & Privacy Review

## 1. End-to-End Data Lifecycle Inventory

| Stage / Component | Data Transmitted | Data Stored at Rest | Retention & Bounds | Deletion / Revocation Mechanism |
|---|---|---|---|---|
| **Windows Desktop (`Synora`)** | Protocol v1 JSON (`appId`, `displayName`, `title`, `body`, UTC timestamps, `sourceDeviceId`) over HTTPS; Bearer token in `Authorization` header. | `LocalFolder\config\*.json` (non-secret URLs, device IDs, app AUMIDs); `ntfy-token.dpapi` & `relay-token.dpapi` (Windows DPAPI `LOCAL=user`). **Zero notification titles/bodies persisted.** | Settings kept until reset/uninstall; in-memory dedup set capped at `2,000` IDs. | **Remove Token**, **Disconnect / Revoke**, **Reset Relay Config**, or Windows Uninstall. |
| **Synora Relay (`Synora.Relay`)** | Receives Protocol v1 JSON; forwards APNs `aps.alert` + `synora` metadata (`<= 4,096`B) over HTTP/2 with ES256 JWT. | `relay-state.json`: device IDs, SHA-256 token hashes, hashed pairing sessions, `ApnsDeviceToken`, and `DeliveryAuditRecord` metadata (`MessageId`, `NotificationId`, outcome). **Zero plaintext tokens and zero notification titles/bodies.** | Completed/expired pairing sessions pruned after `24h`; audit log capped at `5,000` records; corrupt files moved to `.corrupt`. | **Disconnect / Revoke** (`POST /api/v1/devices/{id}/revoke`) immediately rejects tokens (`HTTP 401`); delete `relay-state.json` to wipe all devices. |
| **iOS Companion (`Synora`)** | Pairing token/code (`POST /api/v1/pairing/complete`), APNs token (`POST .../apns-token`), Bearer token (`GET /devices/paired`, `POST .../revoke`). | Apple Keychain (`kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly`) for credentials; `ApplicationSupport/Synora/inbox.json` (`completeFileProtectionUntilFirstUserAuthentication`) for received alerts. | Inbox capped at `100` non-expired items; expired items pruned on load, ingest, and foreground resume. | **Swipe-delete**, **Clear All**, or **Disconnect & Unpair** (revokes on Relay + clears Keychain + wipes Inbox). |

---

## 2. Security Controls & Honest Risk Boundaries
- **Transport Security:** Production Relay rejects non-HTTPS (`HTTP 426`), processes `X-Forwarded-Proto` only from loopback reverse proxies (`UseForwardedHeaders`), and Windows, Relay APNs, and iOS clients all disable HTTP redirects (`AllowAutoRedirect = false` / `RedirectBlockingDelegate`).
- **Authentication & Abuse Controls:** 256-bit Bearer tokens, single-use QR tokens, 8-char manual codes (5m TTL, 5-attempt lockout, SHA-256 constant-time lookup), per-IP rate limiting (`10/min` register, `15/min` pairing, `120/min` ingest), `windows:publish` vs `ios:read` scope isolation, and displaced-peer auto-revocation on re-pairing (`SEC-P4-01`).
- **Privacy Limitations (Overstatement Guard):**
  - Notification content is **not** end-to-end encrypted between Windows and iOS because `Synora.Relay` maps Protocol v1 JSON into Apple's cleartext `aps.alert` JSON for APNs banner display, and Apple APNs itself requires readable alert fields to render system notifications. Users should only forward notifications through a Relay instance they own/trust and use **Allowlist**/**Blocklist** filtering to exclude sensitive apps.
  - Physical-device Keychain, `completeFileProtectionUntilFirstUserAuthentication`, and live Apple APNs TLS/HTTP2 behavior remain **source-audited only** until macOS/iPhone validation runs.
