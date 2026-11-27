# Synora — iOS Test & Runtime Audit Report (P4.1–P4.3)

## 1. Execution Honesty Summary
- **XCTest Execution:** **Blocked on Windows 11** (`swift` / `xcodebuild` / iOS Simulator unavailable).
- **iOS Simulator UI & Lifecycle Execution:** **Blocked on Windows 11**.
- **Physical iPhone Testing:** **Blocked** (no Mac, no connected iPhone, no Apple Developer signing credentials).
- **Source-Level Runtime Audit & Test Suite Expansion:** **Completed** — inspected every view, store, permission handler, networking client, Keychain wrapper, and delegate callback, fixed genuine runtime defects, and expanded `SynoraProtocolAndSecurityTests.swift` from **5** to **9** `XCTest` methods.

---

## 2. Prepared `XCTest` Suite (`ios/SynoraTests/SynoraProtocolAndSecurityTests.swift`)

| # | Test Method | Coverage Area | Status |
|---|---|---|---|
| 1 | `testProtocolV1DecodesValidJson` | Protocol v1 JSON decoding & field validation | Authored (Execution Blocked on Windows) |
| 2 | `testDotNetFractionalSecondIso8601TimestampsDecodeAcrossProtocolRelayAndApns` | `.NET` 7-digit fractional-second `DateTimeOffset` compatibility (`SynoraISO8601`) | **Added in P4.1–P4.3** (Execution Blocked on Windows) |
| 3 | `testPairingParserRejectsHttpAndExpiredPayloads` | `synora://pair` HTTPS enforcement & TTL expiry rejection | Authored (Execution Blocked on Windows) |
| 4 | `testRelayApiClientEnforcesHttpsAndSupportsManualPairingDto` | `RelayAPIClient` HTTPS enforcement, loopback dev toggle, and `CompletePairingRequestDTO` optional `pairingSessionId` | **Added in P4.1–P4.3** (Execution Blocked on Windows) |
| 5 | `testInMemoryCredentialStoreRoundTrip` | `CredentialStoring` save/load/clear contract | Authored (Execution Blocked on Windows) |
| 6 | `testRelayCompletePairingResponseDecodesCleanly` | `/api/v1/pairing/complete` DTO decoding | Authored (Execution Blocked on Windows) |
| 7 | `testInboxNotificationParsesApnsPayloadDeduplicatesAndPrunesExpired` | APNs `userInfo` parsing (with fractional-second ISO-8601) and expiry filtering | Updated in P4.1–P4.3 (Execution Blocked on Windows) |
| 8 | `testFileInboxStorePersistsBoundsDeduplicatesAndRecoversFromCorruptJson` | `FileInboxStore` disk persistence, `maxItems` cap, dedup, and `.corrupt` backup recovery | **Added in P4.1–P4.3** (Execution Blocked on Windows) |
| 9 | `testAppStateIngestReadDeleteClearAndUnpair` | `AppState` deduplication, read state, inbox clear, and credential wipe on unpair | **Added in P4.1–P4.3** (Execution Blocked on Windows) |

---

## 3. Runtime & Logic Bugs Discovered and Fixed by Code Audit

| ID | Area | Runtime Bug Discovered | Fix Applied |
|---|---|---|---|
| **FIX-05** | **Relay & APNs Date Decoding** | `.NET` `DateTimeOffset` serializes 7 fractional second digits (`2026-11-28T02:05:36.1234567+00:00`), which Apple's default `.iso8601` decoder and `ISO8601DateFormatter()` reject — breaking `/api/v1/devices/paired` decoding and causing `InboxNotificationItem.fromApnsUserInfo` to silently drop real timestamps/expiry. | Added `SynoraISO8601` supporting both fractional-second and standard ISO-8601 dates across `NotificationProtocolMessageV1`, `PairingPayloadParser`, `InboxNotificationItem`, `RelayAPIClient`, and `FileInboxStore`. |
| **FIX-06** | **Networking & Manual Pairing Security** | `RelayAPIClient.buildUrl` accepted scheme-less or `http://` remote URLs in Manual Pairing / Settings, risking sending pairing codes or Bearer tokens over cleartext HTTP; HTTP `404`/`426`/`429` returned generic status messages. | Enforced `https://` in `RelayAPIClient.buildUrl` (with explicit `allowLoopbackHttpForLocalDev` flag for local tests) and mapped `404`, `409`, `426`, and `429` to actionable `RelayAPIError` descriptions. |
| **FIX-07** | **Notification Tap Navigation & Cold-Launch Lifecycle** | `AppState.selectedMessageId` was never observed by `ContentView` or `InboxView`, so tapping a push banner never opened the Inbox item; `NotificationManager` could drop cold-launch notification taps arriving before `SynoraApp`'s `.task` attached callbacks; foreground resume (`scenePhase == .active`) did not refresh permission status or prune expired items; already-authorized launches did not re-verify APNs registration. | Buffered cold-launch events in `NotificationManager`, requested APNs registration when already authorized, wired `TabView(selection:)` in `ContentView` + `NavigationStack(path:)` in `InboxView` to `selectedMessageId`, and handled `scenePhase == .active` in `SynoraApp`. |
| **FIX-08** | **Local Inbox Storage (`FileInboxStore` + `AppState`)** | `AppState.notifications` grew unbounded in memory even though `FileInboxStore` capped disk storage to 100 items; corrupt `inbox.json` files were left in place rather than backed up to `inbox.json.corrupt`. | Capped `AppState.notifications` to `AppState.maxInboxItems` (`100`), deduplicated/bounded `FileInboxStore.load`, and added atomic `.corrupt` backup recovery on malformed JSON. |
| **FIX-09** | **Camera & Notification Permissions UX** | On iOS Simulator (`AVCaptureDevice.default(for: .video) == nil`), `QrScannerView` displayed a blank black screen; `.restricted` camera state was mislabeled as denied; `HomeView` lacked recovery guidance and an **Open iOS Settings** link when notification permission was `.denied`. | Added explicit **Camera Unavailable** (Simulator/no-camera) and **Camera Restricted** states in `QrScannerView`, and added recovery guidance + **Open iOS Settings** link in `HomeView` when notifications are `.denied`. |

---

## 4. Subsystem Inspection Summary
- **Keychain (`KeychainCredentialStore`):** Uses `kSecClassGenericPassword` with `kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly` (excluded from iCloud/iTunes backups; readable after first unlock). `AppState.unpair()` revokes on Relay (best-effort) and clears Keychain + local inbox.
- **Local Inbox (`FileInboxStore`):** Writes to `ApplicationSupport/Synora/inbox.json` with `[.atomic, .completeFileProtectionUntilFirstUserAuthentication]`, 100-item bound, `messageId`/`notificationId` deduplication, expiry pruning, and `.corrupt` recovery.
- **APNs Boundary (`NotificationManager` + `SynoraAppDelegate`):** Guarded by `#if canImport(UIKit) && !targetEnvironment(simulator)` so Simulator clearly reports `"Unavailable (Simulator/Host)"` without fabricating tokens.
