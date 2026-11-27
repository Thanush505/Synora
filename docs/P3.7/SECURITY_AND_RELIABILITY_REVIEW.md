# Synora P3.7 — Security & Reliability Review

## 1. Security Review Summary & Findings

| ID | Severity | Component | Finding & Root Cause | Fix Implemented & Verification | Remaining Risk |
|---|---|---|---|---|---|
| **SEC-01** | **High** | `Synora.Relay` (`/api/v1/devices/register`) | Device registration endpoint lacked rate limiting, enabling unbounded file growth in `JsonFileRelayStore`. | Added `"register"` fixed-window rate limiter (`10/min` -> `HTTP 429`). Verified via `RelayEndpointsAndSecurityTests.ManualCodePairing_UsesHashedLookup_AndRegistrationRateLimitEnforced`. | Single-host rate limiter is in-memory; multi-instance cloud scaling will need distributed rate limiting + DB storage. |
| **SEC-02** | **Medium** | `Synora.Relay` (`PairingSessionRecord`) | 8-character `ManualCode` was stored in plaintext in `relay-state.json` and compared via `string.Equals`. | Replaced with `ManualCodeHash` (SHA-256) and constant-time comparison (`CryptographicOperations.FixedTimeEquals`), plus 5-attempt lockout. Verified in tests. | 8-char alphanumeric lookup code has lower entropy than 256-bit QR token; mitigated by 5-minute TTL, 5-attempt lockout, and rate limiting. |
| **SEC-03** | **Medium** | `Synora.Relay` (`JsonFileRelayStore`) | Expired pairing sessions were never pruned from `relay-state.json`, and corrupted state files were overwritten without backup. | Added automatic 24h pruning of non-pending pairing sessions and `.corrupt` backup on JSON parse failure. Verified via `JsonFileRelayStore_CorruptedFileBackedUp_AndAuditStorageBounded`. | JSON file storage is suitable for single-node dev/personal deployment; production multi-user hosting should migrate to SQLite/PostgreSQL. |
| **SEC-04** | **Medium** | `ios` (`RelayAPIClient.swift`) | Default `URLSession` follows HTTP `3xx` redirects, risking Bearer token leakage if a relay endpoint redirects. | Added `RedirectBlockingDelegate` (`willPerformHTTPRedirection` -> `nil`), matching Windows `AllowAutoRedirect = false`. | Source-verified; requires macOS Xcode build/execution for runtime verification. |
| **REL-01** | **Medium** | `Synora` (`MainViewModel` / `MainWindow`) | No dedicated UI recovery action to wipe corrupted/revoked Windows Relay credentials and reset Relay config. | Added **Reset Relay Config** (`ResetRelayConfigurationAsync`) clearing DPAPI token & `relay-settings.json` cleanly. | None. |
| **INF-01** | **Low** | Repo Secret Scan | Verified `0` committed `.p8` keys, `*.dpapi` files, or synthetic/real tokens in source tree (`SECRET_SCAN_HITS=0`). | Added `*.p8`, `*.dpapi`, and `relay/src/Synora.Relay/data/` to `.gitignore`. | Standard operational care required when provisioning `.p8` keys on deployment host. |

> **Scope Honesty:** This review is a code-level security and reliability hardening pass supported by automated unit and integration tests. It is **not** a third-party penetration test, and iOS/APNs runtime paths remain unexecuted on this Windows-only host.

---

## 2. Endpoint-by-Endpoint Authorization Matrix (`Synora.Relay`)

| Endpoint | Auth Required | Scope / Ownership Check | Abuse Protection |
|---|---|---|---|
| `GET /health` | None | Public health metadata only (no secrets) | Minimal static response |
| `POST /api/v1/devices/register` | None (Initial enrollment) | Issues server-generated UUID + 256-bit token (hashed at rest) | `"register"` rate limit (`10/min`) |
| `POST /api/v1/pairing/initiate` | Bearer | `Windows` + `windows:publish` | `"pairing"` rate limit (`15/min`), 5m TTL |
| `POST /api/v1/pairing/complete` | Single-use `PairingToken` or `ManualCode` | Constant-time SHA-256 hash match, TTL check, 5-attempt lockout | `"pairing"` rate limit (`15/min`) |
| `GET /api/v1/pairing/{id}/status` | Bearer | Ownership (`session.WindowsDeviceId == caller.DeviceId`) | `404` on mismatch |
| `POST /api/v1/pairing/{id}/cancel` | Bearer | Ownership (`session.WindowsDeviceId == caller.DeviceId`) | `409` if not `Pending` |
| `GET /api/v1/devices/paired` | Bearer | Returns caller's own paired peer summary only | No tokens returned |
| `POST /api/v1/devices/{id}/revoke` | Bearer | Self OR paired peer (`PairedWithDeviceId`) | Immediate `401` on revoked token |
| `POST /api/v1/devices/{id}/rotate-token` | Bearer | Self only (`caller.DeviceId == id`) | Invalidates old token immediately |
| `POST /api/v1/devices/{id}/apns-token` | Bearer | Self + `RelayDeviceType.Ios` | Token length validation |
| `POST /api/v1/notifications` | Bearer | `Windows` + `windows:publish` + active paired iOS peer | `"ingest"` rate limit (`120/min`), `3584`B limit, expiry, `messageId` dedup |

---

## 3. Data Retention & Privacy Inventory

| Store | Location | Contents | Secrets / Notification Content? | Removal Mechanism |
|---|---|---|---|---|
| **Windows ntfy/Relay/Launch/Filter JSON** | `LocalFolder\config\*.json` | Non-secret settings, app AUMIDs, paired IDs | **No secrets, no titles/bodies** | **Reset Relay Config** / Uninstall |
| **Windows DPAPI Credentials** | `LocalFolder\config\ntfy-token.dpapi`, `relay-token.dpapi` | User-scoped DPAPI (`LOCAL=user`) tokens | Encrypted Bearer tokens | **Remove Token** / **Reset Relay Config** |
| **Relay State JSON** | `relay-state.json` | Device IDs, SHA-256 token hashes, hashed pairing sessions (24h pruned), bounded delivery audit (5,000 max) | **No plaintext tokens, no titles/bodies** | **Disconnect / Revoke** / file delete |
| **iOS Keychain** | Apple Keychain (`AfterFirstUnlockThisDeviceOnly`) | Paired device IDs, Relay URL, scoped `ios:read` token | Protected `ios:read` token | **Disconnect & Unpair** |
| **iOS Inbox JSON** | `ApplicationSupport/Synora/inbox.json` | Up to 100 non-expired received notifications (`completeFileProtectionUntilFirstUserAuthentication`) | Local received alerts only | **Clear All** / Swipe-delete / **Unpair** |

---

## 4. Release Security Checklist (Future Releases)
1. Confirm `Relay:AllowInsecureHttpForDevelopment` is `false` (default outside Development) and Relay is behind TLS 1.2+.
2. Confirm `.p8` APNs key is injected via environment/secret store and never committed.
3. Run `dotnet test Synora.sln -p:Platform=x64` and `dotnet test relay\tests\Synora.Relay.Tests\Synora.Relay.Tests.csproj`.
4. Run `xcodebuild test` on macOS and verify physical iPhone APNs registration + `InboxView` + `Unpair`.
