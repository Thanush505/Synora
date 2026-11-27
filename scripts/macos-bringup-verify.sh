#!/usr/bin/env bash
# Synora — macOS External Bring-Up Verification Script (Phases 1 & 2: P4.1–P4.4)
# Usage on macOS:
#   chmod +x scripts/macos-bringup-verify.sh
#   ./scripts/macos-bringup-verify.sh
# Optional env vars for signed physical-device build verification (NEVER hardcode secrets):
#   APPLE_TEAM_ID=<10-char Team ID>
#   SYNORA_IOS_BUNDLE_ID=com.<org>.synora.ios

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
IOS_DIR="$REPO_ROOT/ios"

echo "=== 1. Verifying macOS, Xcode & XcodeGen ==="
sw_vers
xcodebuild -version
xcrun swift --version
xcodegen --version

echo "=== 2. Generating Synora.xcodeproj from project.yml ==="
cd "$IOS_DIR"
xcodegen generate --spec project.yml
xcodebuild -list -project Synora.xcodeproj

echo "=== 3. Selecting Available iPhone Simulator ==="
SIM_ID="$(xcrun simctl list devices available iPhone | grep -Eo '[0-9A-F-]{36}' | head -n 1)"
if [[ -z "$SIM_ID" ]]; then
  echo "ERROR: No available iPhone Simulator found. Run: xcodebuild -downloadPlatform iOS" >&2
  exit 1
fi
echo "Selected Simulator UDID: $SIM_ID"

echo "=== 4. Building Debug & Release (Unsigned Simulator) ==="
xcodebuild build \
  -project Synora.xcodeproj \
  -scheme Synora \
  -configuration Debug \
  -destination "platform=iOS Simulator,id=$SIM_ID" \
  CODE_SIGNING_ALLOWED=NO

xcodebuild build \
  -project Synora.xcodeproj \
  -scheme Synora \
  -configuration Release \
  -destination "platform=iOS Simulator,id=$SIM_ID" \
  CODE_SIGNING_ALLOWED=NO

echo "=== 5. Executing XCTest Suite (SynoraTests) ==="
xcodebuild test \
  -project Synora.xcodeproj \
  -scheme Synora \
  -destination "platform=iOS Simulator,id=$SIM_ID" \
  CODE_SIGNING_ALLOWED=NO

if [[ -n "${APPLE_TEAM_ID:-}" ]]; then
  BUNDLE_ID="${SYNORA_IOS_BUNDLE_ID:-com.synora.ios}"
  echo "=== 6. Verifying P4.4 Signed Generic iOS Device Build (BundleId=$BUNDLE_ID) ==="
  xcodebuild build \
    -project Synora.xcodeproj \
    -scheme Synora \
    -configuration Debug \
    -destination "generic/platform=iOS" \
    DEVELOPMENT_TEAM="$APPLE_TEAM_ID" \
    PRODUCT_BUNDLE_IDENTIFIER="$BUNDLE_ID"
else
  echo "=== 6. Skipping Signed Physical-Device Build (APPLE_TEAM_ID not set) ==="
fi

echo "=== macOS Bring-Up Verification Succeeded ==="
