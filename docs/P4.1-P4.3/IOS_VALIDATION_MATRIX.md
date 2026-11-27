# Synora — iOS Validation Matrix (P4.1–P4.3)

## 1. Feature & Milestone Validation Matrix

Allowed classifications: `Verified`, `Implemented but not tested`, `Simulator verified`, `Physical device verified`, `Blocked`, `Deferred`.

| Area | Classification | Evidence & Notes |
|---|---|---|
| **Static Source, Contract & Security Audit (`ios/`)** | **Verified** | All 18 Swift files (`16` app + `1` test + `Package.swift`), `project.yml`, `Info.plist`, `Synora.entitlements`, and `Assets.xcassets` inspected against `Synora.Relay`; 0 secret scan hits; Windows (`96/96`) & Relay (`19/19`) unaffected. |
| **Xcode Project Generation (`xcodegen generate`)** | **Blocked** | `ios/project.yml` prepared with `Synora`, `SynoraTests`, and shared `Synora` scheme; execution blocked on Windows 11 (`xcodegen` unavailable). |
| **iOS Compilation (`Synora` + `SynoraTests`)** | **Blocked** | Hard Swift compile error (`FIX-01`) and `Info.plist`/test-target settings resolved in source; execution blocked on Windows 11 (`xcodebuild` unavailable). |
| **Debug Build (iOS Simulator)** | **Blocked** | Requires macOS + Xcode (`xcodebuild build -configuration Debug ... CODE_SIGNING_ALLOWED=NO`). |
| **Release Build (iOS Simulator / Device)** | **Blocked** | Requires macOS + Xcode (plus Apple Developer `DEVELOPMENT_TEAM` for physical-device signing). |
| **XCTest Execution (`SynoraTests` — 9 tests)** | **Blocked** | 9 unit tests authored in `SynoraProtocolAndSecurityTests.swift`; execution requires macOS + Xcode. |
| **Home Screen (`HomeView`)** | **Implemented but not tested** | Pairing status, Relay health check, notification authorization prompt, and `.denied` Settings recovery link implemented; Simulator/device run pending. |
| **Pairing UI (`PairingView`)** | **Implemented but not tested** | Device name input, QR sheet presentation, URI paste, 8-char manual code form, loading indicator, and result banner implemented. |
| **QR Scanning (`QrScannerView`)** | **Implemented but not tested** | `AVCaptureSession` on background `sessionQueue`, Simulator/no-camera fallback view, `.notDetermined`/`.denied`/`.restricted` states implemented; live camera requires physical iPhone. |
| **Manual Pairing (`completeManualCodePairing`)** | **Implemented but not tested** | Fixed `CompletePairingRequestDTO.pairingSessionId` optionality and enforced HTTPS Relay URL validation; live run pending macOS/Simulator. |
| **Relay Communication (`RelayAPIClient`)** | **Implemented but not tested** | Ephemeral `URLSession`, HTTP redirect blocking (`RedirectBlockingDelegate`), HTTPS enforcement, `.NET` fractional-second ISO-8601 decoding, and `401/403/404/409/426/429` mapping implemented. |
| **Keychain Storage (`KeychainCredentialStore`)** | **Implemented but not tested** | `kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly` save/load/clear + `InMemoryCredentialStore` test abstraction implemented; Keychain runtime verification requires Simulator/iPhone. |
| **Local Inbox (`InboxView` + `FileInboxStore`)** | **Implemented but not tested** | 100-item bound (memory + disk), `completeFileProtectionUntilFirstUserAuthentication`, `.corrupt` backup recovery, dedup, expiry pruning, detail navigation, swipe-delete, and Clear All implemented. |
| **Permissions (Camera & Notifications)** | **Implemented but not tested** | `NSCameraUsageDescription` + `AVCaptureDevice` flow and `UNUserNotificationCenter` request + `.denied` Settings deep-link implemented. |
| **App Lifecycle (`SynoraApp` + `ContentView`)** | **Implemented but not tested** | Cold-launch notification buffering, tap-to-Inbox detail routing (`selectedMessageId`), and `scenePhase == .active` foreground refresh/expiry pruning implemented. |
| **APNs End-to-End Push Delivery** | **Deferred** | Planned for P4.4 (Apple Signing & APNs Configuration) and P4.7 (Live E2E Validation). |
| **Physical iPhone Installation & Execution** | **Blocked** | Requires macOS + Xcode + paid Apple Developer Team + connected physical iPhone in Developer Mode. |

---

## 2. APNs Boundary Breakdown (Prompt Section 3.7)

| APNs Validation Category | Applies? | Notes |
|---|---|---|
| **Source inspected** | **Yes** | `SynoraAppDelegate`, `NotificationManager`, `InboxNotificationItem.fromApnsUserInfo`, `AppState.registerApnsDeviceToken`, and `ApnsPayloadMapper.cs` inspected and aligned (including fractional-second ISO-8601 fix). |
| **Configuration inspected** | **Yes** | `Synora/Synora.entitlements` (`aps-environment = development`), `Synora/Info.plist` (`UIBackgroundModes = [remote-notification]`), and `project.yml` verified. |
| **Build verified** | **No (Blocked)** | Requires macOS + Xcode. |
| **Mock verified** | **Yes (Relay side only)** | `Synora.Relay.Tests` (`19/19`) verifies ES256 `.p8` JWT generation, 4,096-byte payload truncation, and APNs HTTP/2 response handling via mocked handler; iOS `XCTest` execution remains blocked on Windows. |
| **Live APNs verified** | **No (Deferred to P4.4/P4.7)** | Requires Apple Developer `.p8` key, signed physical iPhone, and HTTPS-reachable `Synora.Relay`. |
