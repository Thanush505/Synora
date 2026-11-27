# Synora iOS Companion (`ios/`)

Native **Swift / SwiftUI** (iOS 17.0+) companion app for Synora (`v0.2.0`).

## Environment Limitation Notice (Windows Host)
This source tree was authored and statically audited on **Windows 11** (through P4.1–P4.3), where macOS, `xcodegen`, `xcodebuild`, `swift`, and iOS Simulator are unavailable:
- Xcode project generation (`xcodegen generate`), compilation, Simulator execution, and `XCTest` runs must be executed on **macOS** following [`../docs/P4.1-P4.3/APPLE_DEVELOPMENT_SETUP.md`](../docs/P4.1-P4.3/APPLE_DEVELOPMENT_SETUP.md).
- Live APNs device registration requires a **paid Apple Developer Program** team and a **physical iPhone** in Developer Mode.

## Structure
- `project.yml` — XcodeGen specification (`Synora` app target, `SynoraTests` unit-test target, shared `Synora` scheme).
- `Package.swift` — Swift Package (`Synora` + `SynoraTests`, iOS 17+).
- `Synora/Info.plist` & `Synora/Synora.entitlements` — Bundle metadata, `UILaunchScreen`, camera permission, `remote-notification` background mode, and `aps-environment` (`development`).
- `Synora/Assets.xcassets/` — `AccentColor` and opaque `1024x1024` `AppIcon.png`.
- `Synora/App/` — `SynoraApp.swift`, `AppState.swift`.
- `Synora/Models/` — `NotificationProtocolV1.swift` (`SynoraISO8601`), `PairingPayloadV1.swift`, `PairedDeviceInfo.swift`, `InboxNotificationItem.swift`.
- `Synora/Security/` — `KeychainStore.swift` (`kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly`).
- `Synora/Storage/` — `InboxStore.swift` (`FileInboxStore` with 100-item bound, file protection, and `.corrupt` recovery).
- `Synora/Networking/` — `RelayAPIClient.swift` (HTTPS-enforced, redirect-blocking `URLSession`).
- `Synora/Notifications/` — `NotificationManager.swift` (APNs boundary + cold-launch buffering; no fabricated tokens).
- `Synora/Views/` — `ContentView.swift`, `HomeView.swift`, `PairingView.swift`, `QrScannerView.swift`, `InboxView.swift`, `SettingsView.swift`.
- `SynoraTests/` — `SynoraProtocolAndSecurityTests.swift` (9 `XCTest` unit tests).
