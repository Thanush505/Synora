# Synora — Windows ↔ iPhone Pairing Integration Report (P4.6)

## 1. Pairing Flow Architecture & Contract Alignment
Both Windows (`RelayDeliveryService`, `PairingPayloadGenerator`, `QrCodeService`, `MainViewModel`) and iOS (`PairingPayloadParser`, `RelayAPIClient`, `QrScannerView`, `PairingView`, `AppState`, `KeychainCredentialStore`) implement **Synora Pairing Protocol v1**:
1. **Windows Registration:** `POST /api/v1/devices/register` (`deviceType: "Windows"`) → issues `windows:publish` Bearer token stored via Windows DPAPI (`LOCAL=user` in `relay-token.dpapi`).
2. **Pairing Initiation:** `POST /api/v1/pairing/initiate` → generates 5-minute `pairingSessionId`, 256-bit single-use `pairingToken` (stored only as SHA-256 `PairingTokenHash`), and 8-character `manualCode` (stored only as SHA-256 `ManualCodeHash`).
3. **QR & Manual Presentation:** Windows renders `synora://pair?v=1&relay=...&pid=...&tok=...&exp=...&did=...&dname=...&code=...` via `QRCoder` PNG plus the 8-character manual code and local expiry timestamp, polling `GET /api/v1/pairing/{id}/status`.
4. **iOS Completion:** iOS scans QR (`AVFoundation`) or submits the 8-character manual code (`POST /api/v1/pairing/complete`), receives a scoped `ios:read` token, and stores `PairedDeviceCredentials` in Apple Keychain (`kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly`).

---

## 2. P4.6 Defects Found & Resolved
1. **Displaced iOS Peer Revocation on Re-Pairing (`SEC-P4-01` — `Program.cs`):** Previously, when a Windows PC paired with a new iPhone (`iPhone-B`), the previously paired `iPhone-A` remained `Active` and could still authenticate or invoke peer revocation against the Windows PC. Fixed in `POST /api/v1/pairing/complete` to automatically revoke any displaced active iOS peer (`Status = Revoked`, `PairedWithDeviceId = null`).
2. **Windows Peer Disconnection Detection (`REL-P4-03` — `RelayDeliveryService.cs` & `MainViewModel.cs`):** Added `GetPairedDeviceSummaryAsync` (`GET /api/v1/devices/paired`) and `ApnsConfigured` health parsing so clicking **Test Relay** on Windows detects if the paired iPhone unpaired/revoked itself on Relay, clearing stale pairing state and disabling Relay forwarding cleanly.
3. **iOS Manual Pairing DTO & HTTPS Validation (Completed in P4.1–P4.3):** Fixed optional `pairingSessionId: String?` in `RelayAPIClient.CompletePairingRequestDTO` and enforced `https://` Relay URL validation on iOS.

---

## 3. Executed Pairing Verification Results

| Scenario | Execution Method | Observed Result |
|---|---|---|
| Windows device registration over HTTPS | Live out-of-process Production HTTPS Relay + xUnit | **`HTTP 201 Created`**, `scope = windows:publish` |
| QR single-use token pairing completion | Live out-of-process Production HTTPS Relay + xUnit | **`HTTP 200 OK`**, `scope = ios:read` |
| Single-use QR token replay rejection | Live out-of-process Production HTTPS Relay + xUnit | **`HTTP 409 Conflict`** (`E2E_REPLAY_STATUS=409`) |
| 8-character manual code pairing & re-pairing | Live out-of-process Production HTTPS Relay + xUnit | **`HTTP 200 OK`** (case-insensitive, SHA-256 hashed lookup) |
| Wrong token/code lockout after max attempts | `RelayEndpointsAndSecurityTests` | **`HTTP 401`** × N then **`HTTP 409 LockedOut`** |
| Pairing session 1s TTL expiry | `RelayEndpointsAndSecurityTests` | **`HTTP 400 BadRequest`** |
| Pairing cancellation (`POST .../cancel`) | `RelayEndpointsAndSecurityTests` | **`HTTP 200 OK`**, subsequent completion rejected (`HTTP 409`) |
| Displaced iOS peer auto-revocation on re-pair | `RePairing_AutomaticallyRevokesDisplacedIosPeer` | Old iOS token returns **`HTTP 401 Unauthorized`** |
| Windows DPAPI token protection & QR PNG generation | `RelayConnectivityAndPairingTests` + `CredentialStoreBoundaryTests` | Passed (no plaintext token on disk or in logs; valid PNG header) |
| Physical iPhone camera QR scan & live Keychain | **Blocked** | Requires macOS + Xcode + signed physical iPhone (`P4.4`). |
