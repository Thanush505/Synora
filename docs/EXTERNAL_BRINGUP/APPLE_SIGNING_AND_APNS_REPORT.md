# Synora — Apple Signing & APNs Configuration Report (P4.4 / External Bring-Up)

## 1. Environment & Credential Availability Check
Inspected directly on the active workspace (`Microsoft Windows NT 10.0.26200.0`):
- **macOS / Xcode / `xcodebuild` / `xcodegen` / `swift`:** `NOT_FOUND` (Windows 11 host only).
- **Apple Developer `TeamId` / `KeyId` / `.p8` Private Key:** Not present in environment variables (`ENV_PRESENT_*=False`), repository (`WORKSPACE_P8_FILES=0`), or deployment folder (`DEPLOY_REAL_ENV_FILES=0`).
- **Physical iPhone USB Presence:** Windows PnP enumerated USB Apple Mobile Device nodes (`CONNECTED_IPHONE_USB_COUNT=4`), **but** compiling, code-signing, provisioning, and deploying an iOS `.app` onto a physical iPhone requires macOS + Xcode + a paid Apple Developer Program Team ID.
- **Gate Status:** **Prepared in Source; Blocked on External macOS + Apple Developer Credentials.**

---

## 2. P4.4 Signing & Entitlements Preparation Completed

| Configuration Artifact | Configured Value | Purpose |
|---|---|---|
| `ios/project.yml` (`Synora` target) | `PRODUCT_BUNDLE_IDENTIFIER: com.synora.ios`, `CODE_SIGN_STYLE: Automatic`, `DEVELOPMENT_TEAM: ""` | Clean non-secret defaults overridable via Xcode UI or `xcodebuild DEVELOPMENT_TEAM=<TEAM_ID> PRODUCT_BUNDLE_IDENTIFIER=<BUNDLE_ID>`. |
| `ios/Synora/Synora.entitlements` (`Debug`) | `<key>aps-environment</key><string>development</string>` | Issues **Sandbox** APNs device tokens during Xcode `Cmd+R` physical-iPhone debugging (`Relay__Apns__UseSandbox=true`). |
| `ios/Synora/SynoraRelease.entitlements` (`Release`) | `<key>aps-environment</key><string>production</string>` | Issues **Production** APNs device tokens for TestFlight / Release distribution (`Relay__Apns__UseSandbox=false`). |
| `Synora.Relay` `GET /health` | `"apnsConfigured": bool`, `"apnsEnvironment": "sandbox" \| "production" \| "none"` | Exposes non-secret APNs readiness and Sandbox/Production target so mismatches are caught immediately before `400 BadDeviceToken` failures. |
| `scripts/macos-bringup-verify.sh` | Automated bash script | Runs `xcodegen`, `Debug`/`Release` Simulator builds, `XCTest` (`9` tests), and optional signed generic-iOS build when `APPLE_TEAM_ID` is exported. |

---

## 3. Exact User Steps Required on macOS & Apple Developer Portal
1. Sign in to **developer.apple.com** (paid Apple Developer Program required for Push Notifications):
   - **Identifiers → + → App IDs:** Register explicit Bundle ID (e.g., `com.<yourorg>.synora.ios`) with **Push Notifications** enabled; record your **10-character Team ID**.
   - **Keys → +:** Create an **Apple Push Notifications service (APNs)** key, download `AuthKey_<KEYID>.p8` once (store outside git, `chmod 600`), and record the **10-character Key ID**.
2. On macOS, run:
   ```bash
   chmod +x scripts/macos-bringup-verify.sh
   APPLE_TEAM_ID="<YOUR_TEAM_ID>" SYNORA_IOS_BUNDLE_ID="com.<yourorg>.synora.ios" ./scripts/macos-bringup-verify.sh
   ```
3. Match `Relay__Apns__BundleId` and `Relay__Apns__UseSandbox` (`true` for Xcode `Debug` run, `false` for Release/TestFlight) on `Synora.Relay`.
