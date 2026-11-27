# Synora — Apple Development Setup Guide (P4.1–P4.3)

## 1. Current Host Environment Observation
- **Inspected Host OS:** Microsoft Windows 11 (`10.0.26200.0`, `win-x64`).
- **macOS / Xcode / `xcodebuild` / `xcodegen` / `swift` / Simulator / Physical iPhone on Current Host:** Not available (`NOT_FOUND`).
- **Preparation Status:** All iOS Swift sources, `XCTest` unit tests, `Info.plist`, `Synora.entitlements`, `Assets.xcassets`, and `project.yml` have been audited, hardened, and prepared so project generation, compilation, and testing can execute immediately on a macOS workstation.

---

## 2. macOS, Xcode & XcodeGen Requirements
- **macOS:** macOS Sonoma `14.5+` or macOS Sequoia `15.0+` (Apple Silicon recommended).
- **Xcode:** Xcode `15.4+` or Xcode `16.0+` with the **iOS 17.0+ SDK** and at least one **iOS Simulator runtime** installed.
- **Swift:** Swift `5.9+` (bundled with Xcode 15/16).
- **XcodeGen:** `2.38+` (`brew install xcodegen`).
- **Apple Developer Program:**
  - *Simulator build & `XCTest`:* No paid Apple Developer account required (`CODE_SIGNING_ALLOWED=NO` supported on Simulator).
  - *Physical iPhone & APNs Push Notifications:* Paid **Apple Developer Program** membership required (Personal/Free provisioning profiles do **not** support the `aps-environment` Push Notifications capability).

---

## 3. Initial macOS Toolchain Setup Steps

Run these commands on your Mac to verify and configure the Apple toolchain:

```bash
# 1. Verify macOS version
sw_vers

# 2. Ensure full Xcode.app (not Command Line Tools alone) is active
sudo xcode-select -s /Applications/Xcode.app/Contents/Developer
xcodebuild -version
xcrun swift --version

# 3. Accept Xcode license & run first-launch component installation if prompted
sudo xcodebuild -license accept
xcodebuild -runFirstLaunch

# 4. Install XcodeGen via Homebrew and verify
brew install xcodegen
xcodegen --version

# 5. Verify installed iOS Simulator runtimes (install via Xcode -> Settings -> Platforms if empty)
xcrun simctl list runtimes
xcrun simctl list devices available
```

If no iOS Simulator runtime is installed yet:
```bash
xcodebuild -downloadPlatform iOS
```

---

## 4. Xcode Project Generation (`P4.2`)

Navigate to the `ios/` directory of the Synora workspace on macOS and generate `Synora.xcodeproj` from `ios/project.yml`:

```bash
cd ios
xcodegen generate --spec project.yml
```

Verify the generated project, targets (`Synora`, `SynoraTests`), and shared scheme (`Synora`):

```bash
xcodebuild -list -project Synora.xcodeproj
```

Expected output includes:
- **Targets:** `Synora`, `SynoraTests`
- **Build Configurations:** `Debug`, `Release`
- **Schemes:** `Synora`

---

## 5. Signing & Capabilities Configuration

`ios/project.yml` uses safe non-secret defaults:
- `PRODUCT_BUNDLE_IDENTIFIER`: `com.synora.ios` (app), `com.synora.ios.tests` (unit tests)
- `CODE_SIGN_STYLE`: `Automatic`
- `DEVELOPMENT_TEAM`: `""` (empty placeholder — never commit real credentials/private keys)
- `CODE_SIGN_ENTITLEMENTS`:
  - `Debug`: `Synora/Synora.entitlements` (`aps-environment` = `development` -> Sandbox APNs)
  - `Release`: `Synora/SynoraRelease.entitlements` (`aps-environment` = `production` -> Production APNs)
- `INFOPLIST_FILE`: `Synora/Info.plist` (`NSCameraUsageDescription`, `UIBackgroundModes: [remote-notification]`, `UILaunchScreen`)
- **Automated Verification Script:** Run `./scripts/macos-bringup-verify.sh` from the repository root on macOS to execute project generation, Debug/Release Simulator builds, and all `XCTest` unit tests in one command.

### Configuring Signing for Physical Device & APNs (Preview for P4.4)
1. Open `Synora.xcodeproj` in Xcode (`open Synora.xcodeproj`).
2. Select the **Synora** project → **Synora** target → **Signing & Capabilities**.
3. Choose your **Apple Developer Team** and set a unique **Bundle Identifier** (e.g., `com.<your-org>.synora.ios`) matching `Relay__Apns__BundleId` on `Synora.Relay`.
4. Confirm **Push Notifications** and **Background Modes → Remote notifications** appear without provisioning errors.

---

## 6. Simulator Selection & Build Commands

### 6.1 Discover an Available iPhone Simulator UDID
Avoid hardcoding a device name that might not exist on your Xcode version. Capture an available iPhone Simulator UDID dynamically:

```bash
SIM_ID=$(xcrun simctl list devices available iPhone | grep -Eo '[0-9A-F-]{36}' | head -n 1)
echo "Selected Simulator UDID: $SIM_ID"
```

### 6.2 Debug Build (Simulator, Unsigned)
```bash
xcodebuild build \
  -project Synora.xcodeproj \
  -scheme Synora \
  -configuration Debug \
  -destination "platform=iOS Simulator,id=$SIM_ID" \
  CODE_SIGNING_ALLOWED=NO
```

### 6.3 Release Build (Simulator, Unsigned Validation)
```bash
xcodebuild build \
  -project Synora.xcodeproj \
  -scheme Synora \
  -configuration Release \
  -destination "platform=iOS Simulator,id=$SIM_ID" \
  CODE_SIGNING_ALLOWED=NO
```

### 6.4 Signed Physical Device Build (Requires Paid Team ID)
```bash
xcodebuild build \
  -project Synora.xcodeproj \
  -scheme Synora \
  -configuration Debug \
  -destination "generic/platform=iOS" \
  DEVELOPMENT_TEAM="<YOUR_10_CHAR_TEAM_ID>" \
  PRODUCT_BUNDLE_IDENTIFIER="<YOUR_UNIQUE_BUNDLE_ID>"
```

---

## 7. Automated Testing (`XCTest`) & Simulator Runtime Validation

### 7.1 Run the Full `SynoraTests` Suite
```bash
xcodebuild test \
  -project Synora.xcodeproj \
  -scheme Synora \
  -destination "platform=iOS Simulator,id=$SIM_ID" \
  CODE_SIGNING_ALLOWED=NO
```

### 7.2 Boot, Install & Launch on iOS Simulator
```bash
xcrun simctl boot "$SIM_ID" || true
open -a Simulator

APP_PATH=$(find ~/Library/Developer/Xcode/DerivedData -path "*/Build/Products/Debug-iphonesimulator/Synora.app" | head -n 1)
xcrun simctl install "$SIM_ID" "$APP_PATH"
xcrun simctl launch "$SIM_ID" com.synora.ios
```

### 7.3 Simulate a Local Push Payload on Simulator (`simctl push`)
While live Apple APNs token registration requires a physical iPhone, iOS Simulator supports local payload injection via `xcrun simctl push`:

```bash
cat > /tmp/synora-test-push.apns << 'EOF'
{
  "Simulator Target Bundle": "com.synora.ios",
  "aps": {
    "alert": {
      "title": "VS Code: Build Succeeded",
      "body": "0 warnings, 0 errors"
    },
    "sound": "default"
  },
  "synora": {
    "v": "1",
    "mid": "sim-msg-001",
    "nid": "win:sim:001",
    "appId": "Microsoft.VisualStudioCode",
    "app": "VS Code",
    "createdUtc": "2026-11-28T02:00:00.0000000Z",
    "expiresUtc": "2027-11-28T02:00:00.0000000Z"
  }
}
EOF

xcrun simctl push "$SIM_ID" com.synora.ios /tmp/synora-test-push.apns
```

---

## 8. Physical iPhone Setup
1. On your iPhone (iOS 17.0+), enable **Settings → Privacy & Security → Developer Mode** and reboot when prompted.
2. Connect the iPhone to your Mac via USB/USB-C and tap **Trust This Computer**.
3. Verify Xcode sees the device: `xcrun xctrace list devices`.
4. In Xcode, select your iPhone as the run destination, ensure **Team** is set under **Signing & Capabilities**, and press **Run (`Cmd+R`)**.

---

## 9. Troubleshooting
| Symptom | Root Cause | Resolution |
|---|---|---|
| `xcode-select: error: tool 'xcodebuild' requires Xcode` | Active developer directory points to Command Line Tools | Run `sudo xcode-select -s /Applications/Xcode.app/Contents/Developer`. |
| `Personal development teams ... do not support Push Notifications` | Free Apple ID selected for physical-device build | Use a paid Apple Developer Program Team ID, or test UI/XCTest in iOS Simulator (`CODE_SIGNING_ALLOWED=NO`). |
| `Unable to find a destination matching the provided destination specifier` | Requested Simulator model/OS not installed | Run `xcrun simctl list devices available` and pass `id=<UDID>`. |
| Camera view shows **Camera Unavailable** on Simulator | iOS Simulator has no hardware video capture device | Expected behavior; tap **Use Manual Pairing** and paste a `synora://pair?...` URI or enter the 8-character manual code. |
| Relay returns `Relay URL must use HTTPS` | Non-HTTPS Relay URL used | Host `Synora.Relay` behind TLS (`Caddyfile.example`); `http://127.0.0.1` is only supported when `allowLoopbackHttpForLocalDev` is explicitly enabled in dev tests. |
