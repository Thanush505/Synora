# Synora — Security Validation Report (P4.5–P4.7)

## 1. Security Controls Verified by Automated & Live Tests

| Control | Status | Test / Live Evidence |
|---|---|---|
| **Production HTTPS Enforcement (`HTTP 426`)** | **Verified** | Plaintext `GET http://127.0.0.1:18892/health` in `Production` returned `HTTP 426`; `ProductionHttpsEnforcement_RejectsPlaintextWith426_AndAcceptsTrustedLoopbackForwardedHttps` passed. |
| **Trusted Loopback Proxy Headers** | **Verified** | `ForwardedHeadersMiddleware` trusts only loopback (`127.0.0.1` / `::1`) by default, preventing remote `X-Forwarded-Proto` spoofing while supporting local Caddy/Nginx TLS termination. |
| **Client HTTPS Enforcement & Redirect Blocking** | **Verified (Windows) / Source-Audited (iOS)** | Windows `RelaySettings.TryNormalizeRelayUrl` + `SocketsHttpHandler.AllowAutoRedirect = false` tested (`RelayConnectivityAndPairingTests`); iOS `RelayAPIClient` enforces `https://` and blocks redirects (`RedirectBlockingDelegate`). |
| **Single-Use Pairing Tokens & Hashed Manual Codes** | **Verified** | `PairingToken` (256-bit) and `ManualCode` (8-char) stored solely as SHA-256 hashes, compared via `CryptographicOperations.FixedTimeEquals`; replay returned `HTTP 409`; lockout after max failed attempts returned `HTTP 409`. |
| **Endpoint Rate Limiting** | **Verified** | Fixed-window per-IP rate limits (`register: 10/min`, `pairing: 15/min`, `ingest: 120/min`) verified returning `HTTP 429 TooManyRequests`. |
| **Scoped Bearer Authentication** | **Verified** | `ios:read` token rejected with `HTTP 403 Forbidden` when attempting `POST /api/v1/notifications` (`windows:publish` required); unauthenticated requests rejected with `HTTP 401`. |
| **Immediate Revocation & Token Rotation** | **Verified** | Revoked and rotated tokens immediately fail `AuthenticateBearerHeader` with `HTTP 401 Unauthorized`. |
| **Displaced Peer Auto-Revocation on Re-Pair (`SEC-P4-01`)** | **Verified** | Re-pairing a Windows PC automatically revokes the previously paired iOS device (`RePairing_AutomaticallyRevokesDisplacedIosPeer`). |
| **Zero Secret / Notification Content Leakage** | **Verified** | Live E2E check (`E2E_STATE_AND_LOGS_SECRET_OR_CONTENT_LEAK=False`) confirmed zero plaintext tokens, manual codes, device tokens, titles, or bodies in `relay-state.json` or Relay stdout logs; repository secret scan returned `SECRET_SCAN_HITS=0`. |
| **At-Rest Credential Protection** | **Verified (Windows DPAPI) / Source-Audited (iOS Keychain)** | Windows `RelayCredentialStore` uses user-scoped DPAPI (`LOCAL=user`); iOS `KeychainCredentialStore` uses `kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly`. |

---

## 2. Remaining Security Items Requiring Live Cloud / Apple Hardware
- Public CA TLS certificate issuance & renewal check (`Let's Encrypt` via Caddy) once deployed to a user-owned domain.
- Physical iPhone Keychain isolation, `FileInboxStore` (`completeFileProtectionUntilFirstUserAuthentication`), and live Apple APNs `.p8` key rotation verification on macOS/iOS (`P4.4` / final device pass).
