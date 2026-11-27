# Synora — End-to-End Notification Delivery Report (P4.7)

## 1. Pipeline Verification Overview

Intended pipeline:
`Windows Notification` → `NotificationCaptureService` / `NotificationProcessor` → `NotificationFilteringService` & `ForwardingPolicy` → `NotificationForwardingCoordinator` → `RelayDeliveryTarget` / `RelayDeliveryService` → `Synora.Relay` → `ApnsDownstreamDeliveryProvider` → `Apple APNs` → `iPhone Presentation & Inbox`.

---

## 2. P4.7 Pipeline Defects Found & Resolved
1. **Transient APNs Failure Swallowing Client Retries (`REL-P4-01` — `Synora.Relay/Program.cs` & `IRelayStore.cs`):** Previously, `POST /api/v1/notifications` recorded `MessageId` in `JsonFileRelayStore` *before* calling `IDownstreamDeliveryProvider.DeliverAsync` and never removed it when APNs failed transiently (`503`, `429`, `ExpiredProviderToken`, timeout, network error). When Windows retried 1s later with the same `MessageId`, Relay returned `200 DuplicateIgnored` without retrying APNs. Fixed by releasing the `MessageId` reservation on transient downstream failure and updating the audit record with the real `DeliveryState` and `ErrorCategory` on terminal completion/rejection.
2. **Windows Relay-Only Deduplication Bypass (`REL-P4-02` — `ForwardingPolicy.cs` & `NotificationForwardingCoordinator.cs`):** When `ntfy` was disabled and only **Relay (iPhone)** forwarding was enabled, `ForwardingPolicy.TryReserveForForwarding` returned `RejectDisabled` without reserving `NormalizedId`, allowing duplicate Windows captures to send multiple Relay notifications and leaving `DeliveryStatusSnapshot.IsForwardingEnabled` as `false`. Fixed by adding `ForwardingPolicy.TryReserveId`, releasing on Relay failure/cancellation, and reflecting active Relay configuration in `DeliveryStatusSnapshot`.

---

## 3. APNs Validation Level Classification (Mandatory Breakdown)

| Validation Level | Status | Evidence |
|---|---|---|
| **APNs configuration inspected** | **Yes (Verified)** | `ApnsOptions`, `ApnsJwtTokenProvider`, `ApnsPayloadMapper`, `ApnsDownstreamDeliveryProvider`, `appsettings.Production.json`, `.env.example`, `Synora.entitlements`, and `Info.plist` audited. |
| **APNs configuration validated** | **Yes (Synthetic Key)** | `GET /health` in `Production` mode verified returning `"downstreamProvider":"APNs","apnsConfigured":true` with a valid P-256 PKCS#8 `.p8` key, 10-char `TeamId`, 10-char `KeyId`, and `BundleId`. Real Apple Developer `.p8` key is **Blocked** (not provisioned yet). |
| **APNs request successfully sent** | **Yes (Local Wire Listener)** / **Blocked (Live Apple `api.push.apple.com`)** | `Synora.Relay` transmitted a real HTTP request to `/3/device/<token>` with `Authorization: bearer <ES256-JWT>`, `apns-topic: com.synora.ios`, `apns-push-type: alert`, `apns-priority: 10`, `apns-expiration`, `apns-id`, and `411`-byte JSON envelope (`aps` + `synora`). |
| **APNs request accepted** | **Yes (Local Wire Stub `HTTP 200` -> `AcceptedByApns`)** / **Blocked (Live Apple Server)** | Verified `HTTP 202 Accepted` (`status: "AcceptedByApns"`) on initial send and `HTTP 200` (`status: "DuplicateIgnored"`) on duplicate retry (`E2E_APNS_WIRE_HITS=1`). |
| **Notification received by iPhone** | **Blocked** | Requires physical iPhone + Apple Developer signing + live Apple APNs `.p8` key. |
| **Notification displayed on iPhone** | **Blocked** | Foreground banner, background/terminated delivery, tap-to-Inbox navigation, and `FileInboxStore` persistence are implemented and statically audited (`P4.1–P4.3`), awaiting macOS/iPhone execution. |

---

## 4. Unpair, Revocation & Re-Pairing Delivery Recovery (Executed Live)
1. Revoked paired iOS device (`POST /api/v1/devices/{iosId}/revoke`) → **`HTTP 200 OK`**.
2. Verified revoked iOS token immediately rejected on `GET /api/v1/devices/paired` → **`HTTP 401 Unauthorized`**.
3. Verified Windows notification publish while iOS peer is revoked rejected → **`HTTP 409 Conflict`**.
4. Re-paired via 8-character manual code (`iPhone-RePaired`) and re-sent notification → **`HTTP 202 Accepted` (`AcceptedByApns`)**, `TOTAL_APNS_WIRE_HITS=2`.
