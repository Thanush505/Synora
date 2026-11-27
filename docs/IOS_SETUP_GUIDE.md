# Synora iOS Setup Guide (`v0.2.0`)

> **Environment Note:** `ios/` was authored and statically audited on Windows 11 (through External Bring-Up prep) and has **not** yet been compiled in Xcode. Follow these steps on macOS. See [APPLE_DEVELOPMENT_SETUP.md](P4.1-P4.3/APPLE_DEVELOPMENT_SETUP.md) and [APPLE_SIGNING_AND_APNS_REPORT.md](EXTERNAL_BRINGUP/APPLE_SIGNING_AND_APNS_REPORT.md).

## Prerequisites
- macOS `14.5+` with **Xcode 15.4+ / 16+** (iOS 17+ SDK & iOS Simulator runtime) and **XcodeGen** (`brew install xcodegen`).
- **Apple Developer Program** membership (required for Push Notifications / APNs entitlement on physical devices; not required for unsigned Simulator builds and `XCTest`).
- An APNs Auth Key (`.p8`) created in Apple Developer Portal (**Certificates, Identifiers & Profiles → Keys**).

## Automated Bring-Up on macOS (`scripts/macos-bringup-verify.sh`)
```bash
chmod +x scripts/macos-bringup-verify.sh
# Unsigned Simulator Debug/Release builds + 9 XCTest unit tests:
./scripts/macos-bringup-verify.sh

# Include signed generic-iOS device build verification:
APPLE_TEAM_ID="<YOUR_10_CHAR_TEAM_ID>" SYNORA_IOS_BUNDLE_ID="com.<yourorg>.synora.ios" ./scripts/macos-bringup-verify.sh
```

## Entitlements & APNs Environment Matching
- **`Debug` configuration** uses `Synora/Synora.entitlements` (`aps-environment = development`) → set `Relay__Apns__UseSandbox=true` on `Synora.Relay`.
- **`Release` configuration** uses `Synora/SynoraRelease.entitlements` (`aps-environment = production`) → set `Relay__Apns__UseSandbox=false` on `Synora.Relay`.
