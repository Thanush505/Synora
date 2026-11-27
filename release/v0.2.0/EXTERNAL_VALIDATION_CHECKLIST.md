# Synora `v0.2.0` — External Validation Checklist (Pre-Tag Promotion Gate)

Complete every item below before creating the final production Git tag `v0.2.0`:

## 1. Public Relay Deployment (`P4.5`)
- [ ] Deploy `Synora.Relay_0.2.0_deploy_bundle.zip` (or Docker Compose stack) on a Linux VPS behind Caddy TLS 1.2/1.3 (`docs/P4.5-P4.7/DEPLOYMENT_AND_OPERATIONS_GUIDE.md`).
- [ ] Provision `AuthKey_<KEYID>.p8` (`chmod 640`, outside git) and `/etc/synora-relay/synora-relay.env` (`AllowedHosts`, `TeamId`, `KeyId`, `BundleId`, `UseSandbox`).
- [ ] Run from Windows 11:
  ```powershell
  .\scripts\verify-public-relay.ps1 -RelayUrl "https://relay.<yourdomain>" -ExpectedApnsEnvironment "sandbox"
  ```
  Confirm DNS resolution, valid public CA TLS certificate, `apnsConfigured: true`, and `HTTP 401` on unauthenticated `/api/v1/notifications`.

## 2. macOS Build, `XCTest` & Apple Signing (`P4.1–P4.4`)
- [ ] Copy repository to macOS (Xcode 15.4+/16+ & XcodeGen installed) and run:
  ```bash
  chmod +x scripts/macos-bringup-verify.sh
  APPLE_TEAM_ID="<YOUR_10_CHAR_TEAM_ID>" SYNORA_IOS_BUNDLE_ID="<YOUR_BUNDLE_ID>" ./scripts/macos-bringup-verify.sh
  ```
- [ ] Confirm `Synora` `Debug` + `Release` builds succeed and all `9/9` `SynoraTests` pass.
- [ ] Install signed `Synora` build onto a physical iPhone (iOS 17+, Developer Mode enabled), grant Notifications & Camera permissions, and confirm `NotificationManager` reports `Registered` with APNs.

## 3. Physical Windows ↔ iPhone End-to-End Validation (`P4.6–P4.7`)
- [ ] Open `Synora` (`0.2.0.0`) on Windows 11, enter `https://relay.<yourdomain>`, click **Test Relay**, and confirm `Relay reachable (APNs configured [sandbox])`.
- [ ] Click **Pair New iPhone**, scan the QR code with the physical iPhone, and confirm paired status on both devices.
- [ ] Enable **Forward live notifications to paired iPhone (Relay)**, start Windows capture, and trigger a live Windows notification.
- [ ] Confirm iPhone receives and displays the push banner in **foreground**, **background**, and **terminated (cold launch)** states.
- [ ] Tap a notification banner and confirm Synora opens the **Inbox** tab to the matching `NotificationDetailView` and persists across app relaunch.
- [ ] Tap **Disconnect & Unpair**, verify subsequent Windows delivery is rejected (`HTTP 409`), re-pair via 8-character manual code, and verify delivery recovery.

## 4. Final Tag Promotion
- [ ] Once all boxes above are verified, switch `Relay__Apns__UseSandbox=false` when moving to a `Release` / TestFlight iOS build (`SynoraRelease.entitlements`), and tag the verified commit:
  ```bash
  git tag -a v0.2.0 -m "Synora v0.2.0 MVP Release"
  ```
