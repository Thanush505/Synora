# Synora — macOS & Xcode Bring-Up Runbook (`EXT-01`)

## 1. Minimum macOS Environment Requirements
- **macOS:** Sonoma `14.5+` or Sequoia `15.0+` (Apple Silicon recommended).
- **Xcode:** Xcode `15.4+` or `16.x` with iOS `17.0+` SDK and at least one iOS Simulator runtime.
- **Command-Line Tools:** Active developer dir set to `/Applications/Xcode.app/Contents/Developer`.
- **XcodeGen:** `2.38+` (`brew install xcodegen`).
- **Swift Packages / External Dependencies:** None (`ios/` uses Apple SDK frameworks only).

## 2. Step-by-Step Mac Execution Procedure
```bash
# 1. Verify toolchain
sw_vers
sudo xcode-select -s /Applications/Xcode.app/Contents/Developer
xcodebuild -version
xcrun swift --version
brew install xcodegen && xcodegen --version

# 2. Clone verified repository & check baseline
git clone https://github.com/Thanush505/Synora.git
cd Synora
git log -1 --oneline

# 3. Run automated project generation, Debug/Release Simulator builds & 9 XCTest unit tests
chmod +x scripts/macos-bringup-verify.sh
./scripts/macos-bringup-verify.sh

# 4. Run signed generic-iOS build once Apple Team ID & unique Bundle ID are ready
APPLE_TEAM_ID="<10_CHAR_TEAM_ID>" SYNORA_IOS_BUNDLE_ID="com.<org>.synora.ios" ./scripts/macos-bringup-verify.sh
```

## 3. Simulator & Physical iPhone Launch
- **Simulator:** Open `ios/Synora.xcodeproj`, select an iPhone Simulator, press `Cmd+R`, verify Home, Pairing (`Camera Unavailable` fallback), Inbox (`xcrun simctl push`), and Settings.
- **Physical iPhone:** Connect iPhone (iOS 17+, **Developer Mode** ON), set **Team** & **Bundle Identifier** in **Signing & Capabilities**, press `Cmd+R`, grant Notifications & Camera, and complete [`PHYSICAL_IPHONE_VALIDATION_CHECKLIST.md`](PHYSICAL_IPHONE_VALIDATION_CHECKLIST.md).
