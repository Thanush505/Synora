# Synora — Live APNs Notification Delivery Report (P4.7 / External Bring-Up)

## 1. Honest APNs Validation Level Status

| Validation Stage | Status | Evidence / Blocker |
|---|---|---|
| **1. APNs configuration & code inspected** | **Verified** | `ApnsJwtTokenProvider`, `ApnsPayloadMapper`, `ApnsDownstreamDeliveryProvider`, `Synora.entitlements` (`development`), and `SynoraRelease.entitlements` (`production`) inspected. |
| **2. APNs configuration validated (`/health`)** | **Verified (Local Synthetic) / Blocked (Real Apple Key)** | Verified `/health` reports `"apnsConfigured": true` + `"apnsEnvironment": "sandbox" \| "production"`. Real Apple `.p8` key not yet provided. |
| **3. APNs HTTP request sent** | **Verified (Local Wire Listener) / Blocked (Live Apple `api.push.apple.com`)** | Verified live out-of-process Relay sending `/3/device/<REDACTED_TOKEN>` (`411` bytes, `apns-topic: com.synora.ios`, `apns-push-type: alert`, `apns-priority: 10`, ES256 `Authorization`). |
| **4. APNs request accepted (`HTTP 200`)** | **Verified (Local Wire Stub -> `AcceptedByApns`) / Blocked (Live Apple Server)** | Cannot send to `api.sandbox.push.apple.com` or `api.push.apple.com` without an Apple-issued `.p8` key and genuine iOS device token. |
| **5. Notification received on physical iPhone** | **Blocked** | Requires signed iOS app on physical iPhone + live Apple APNs credentials + public HTTPS Relay. |
| **6. Foreground / Background / Cold-Launch Tap & Inbox Display** | **Implemented & Audited; Runtime Blocked** | Cold-launch buffering (`NotificationManager`), tab/detail routing (`ContentView` + `InboxView`), and 100-item protected `FileInboxStore` implemented and awaiting physical-device execution. |

---

## 2. Sandbox vs Production Alignment Rule (Critical for Cutover)
- **Xcode `Debug` build on physical iPhone** uses `Synora/Synora.entitlements` (`aps-environment = development`) → set `Relay__Apns__UseSandbox=true` on Relay and verify `/health` shows `"apnsEnvironment": "sandbox"`.
- **Xcode `Release` / Archive / TestFlight build** uses `Synora/SynoraRelease.entitlements` (`aps-environment = production`) → set `Relay__Apns__UseSandbox=false` on Relay and verify `/health` shows `"apnsEnvironment": "production"`.
