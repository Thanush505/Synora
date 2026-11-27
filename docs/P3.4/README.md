# Synora P3.4 — iPhone App Foundation

- **Stack:** Native Swift / SwiftUI (iOS 17+) under `ios/` (`Package.swift`, `Synora/`, `SynoraTests/`).
- **Structure:** `AppState`, `SynoraApp`, `ContentView`, `HomeView`, `PairingView`, `InboxView`, `SettingsView`, `NotificationProtocolMessageV1`, `PairingPayloadParser`, `KeychainCredentialStore` (`kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly`), `RelayAPIClient` (`URLSession`), and `NotificationManager` (`UNUserNotificationCenter` + APNs registration boundary).
- **Environment Limitation:** Authored on Windows 11 where `swift` and `xcodebuild` are unavailable. Swift source files and XCTest unit tests (`ios/SynoraTests/SynoraProtocolAndSecurityTests.swift`) are ready to open in Xcode on macOS, but have not been compiled or executed on macOS/iOS Simulator.
