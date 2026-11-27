# Synora — iOS Build & Static Audit Report (P4.1–P4.3)

## 1. Environment & Execution Status
- **Host Environment:** Microsoft Windows 11 (`10.0.26200.0`).
- **Apple Build Toolchain (`xcodegen`, `xcodebuild`, `swift`, `xcrun`):** **Unavailable on host (`NOT_FOUND`).**
- **Xcode Project Generation (`Synora.xcodeproj`):** **Blocked on Windows** (`ios/project.yml` prepared and audited for `xcodegen generate` on macOS).
- **Debug & Release Compilation:** **Blocked on Windows** (full line-by-line Swift 5.9 / SwiftUI / SDK / contract audit completed; genuine compile-time and Xcode configuration blockers resolved in source).

---

## 2. Prepared XcodeGen Project Specification (`ios/project.yml`)

| Property | Configured Value |
|---|---|
| **Project Name** | `Synora` (`Synora.xcodeproj`) |
| **Shared Scheme** | `Synora` (builds `Synora` + runs `SynoraTests` in `test` action) |
| **Build Configurations** | `Debug`, `Release` |
| **Deployment Target** | `iOS 17.0` (`TARGETED_DEVICE_FAMILY = 1` — iPhone) |
| **Swift Version** | `5.9` |
| **App Target** | `Synora` (`type: application`, bundle ID `com.synora.ios`, `MARKETING_VERSION = 0.2.0`, `CURRENT_PROJECT_VERSION = 1`) |
| **App Info.plist** | `Synora/Info.plist` (complete bundle metadata + `UILaunchScreen` + `NSCameraUsageDescription` + `UIBackgroundModes: [remote-notification]`) |
| **App Entitlements** | `Synora/Synora.entitlements` (`aps-environment = development`) |
| **Asset Catalog** | `Synora/Assets.xcassets` (`AccentColor.colorset` + `AppIcon.appiconset` with opaque `1024x1024` `AppIcon.png`) |
| **Signing Style** | `CODE_SIGN_STYLE = Automatic`, `DEVELOPMENT_TEAM = ""` (user-supplied on macOS) |
| **Test Target** | `SynoraTests` (`type: bundle.unit-test`, bundle ID `com.synora.ios.tests`, `GENERATE_INFOPLIST_FILE = YES`, hosted by `Synora`) |

---

## 3. Pre-Xcode Errors & Configuration Defects Found and Fixed

Although `xcodebuild` could not be run on Windows, static inspection against Swift 5.9, Apple SDK APIs, XcodeGen rules, and `Synora.Relay` contracts identified and fixed the following real build/project defects:

| ID | Category | File(s) | Defect Found | Fix Applied |
|---|---|---|---|---|
| **FIX-01** | **Hard Swift Compiler Error** | `ios/Synora/Networking/RelayAPIClient.swift` | `CompletePairingRequestDTO.pairingSessionId` was declared as non-optional `String`, while `completePairingWithManualCode` passed `pairingSessionId: nil` (`'nil' is not compatible with expected argument type 'String'`). | Changed `pairingSessionId` to optional `String?`, matching `Synora.Relay` `CompletePairingRequest`. |
| **FIX-02** | **XcodeGen Scheme & Test Target Failure** | `ios/project.yml` | Missing `schemes:` block meant `xcodebuild test -scheme Synora` was not guaranteed to exist or include `SynoraTests`; `SynoraTests` lacked `GENERATE_INFOPLIST_FILE: YES`, which causes missing `SynoraTests/Info.plist` build failure. | Added explicit shared `Synora` scheme (`build` + `test` -> `SynoraTests`) and `GENERATE_INFOPLIST_FILE: YES`, `PRODUCT_BUNDLE_IDENTIFIER`, and `SWIFT_VERSION` on `SynoraTests`. |
| **FIX-03** | **Incomplete App `Info.plist` & Missing Asset Catalog** | `ios/Synora/Info.plist`, `ios/Synora/Assets.xcassets/*`, `ios/Package.swift` | `Info.plist` omitted `CFBundleExecutable`, `CFBundleName`, `CFBundlePackageType`, `LSRequiresIPhoneOS`, and `UILaunchScreen` (causing Simulator install failures or legacy 320×480 letterboxed mode), and `Assets.xcassets` was absent; `Package.swift` did not exclude `Synora.entitlements`. | Completed all standard iOS bundle keys + `UILaunchScreen` in `Info.plist`, added `Assets.xcassets` (`AccentColor` + opaque `1024x1024` `AppIcon.png`), and excluded `Synora.entitlements` and `Assets.xcassets` in `Package.swift`. |
| **FIX-04** | **Xcode Main-Thread Runtime Warning** | `ios/Synora/Views/QrScannerView.swift` | `AVCaptureSession.stopRunning()` was called on the main thread in `viewWillDisappear` and `metadataOutput`, which triggers Xcode's Main Thread Performance Checker warning and races `DispatchQueue.global`. | Routed `startRunning()` and `stopRunning()` through a serial background `sessionQueue` (`com.synora.ios.qr-capture`). |

---

## 4. Build Results Summary

| Build Check | Status | Notes |
|---|---|---|
| `xcodegen generate` (`Synora.xcodeproj`) | **Blocked (Windows Host)** | Spec validated by inspection; ready to execute on macOS. |
| `Synora` (`Debug`, iOS Simulator) | **Blocked (Windows Host)** | Known compile blocker (`FIX-01`) and `Info.plist`/asset defects (`FIX-03`) resolved in source. |
| `Synora` (`Release`, iOS Simulator unsigned) | **Blocked (Windows Host)** | Ready to run with `CODE_SIGNING_ALLOWED=NO` on macOS. |
| `Synora` (Signed Physical Device) | **Blocked (Windows Host + No Signing Team)** | Requires macOS + Xcode + paid Apple Developer `DEVELOPMENT_TEAM`. |
| `SynoraTests` (`Debug`, iOS Simulator) | **Blocked (Windows Host)** | `GENERATE_INFOPLIST_FILE: YES` and shared scheme wired in `project.yml`. |
