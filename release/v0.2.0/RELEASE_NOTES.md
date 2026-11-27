# Synora `v0.2.0` Release Notes (Release Candidate)

**Version:** `0.2.0` (`0.2.0.0` MSIX)  
**Release Decision (P4.8):** **Release Candidate Approved — External Validation Pending**  
**Checksums & Artifacts:** See [`SHA256SUMS.txt`](SHA256SUMS.txt) and [`../../docs/P4.8/RELEASE_ARTIFACTS.md`](../../docs/P4.8/RELEASE_ARTIFACTS.md)

## Highlights
- **Windows Capture & Filtering:** `UserNotificationListener` live capture, Phone Link exclusion, normalized `CapturedNotification` pipeline, and per-app `AllApplications` / `Allowlist` / `Blocklist` filtering with AUMID discovery.
- **Dual Delivery Targets (`Synora/0.2.0`):** `ntfy` outbound delivery (DPAPI Bearer auth + 3-attempt exponential backoff) **and** `RelayDeliveryTarget` (`Protocol v1`, 4 KB-safe UTF-8 truncation, Relay-only deduplication, peer-revocation detection, and `apnsEnvironment` `[sandbox|production]` health diagnostics).
- **System Tray & Startup:** Native Win32 system tray icon with dynamic operational tooltip/menu diagnostics, close-to-tray, single-instance activation, and MSIX `StartupTask` / launch-to-tray / auto-start capture settings.
- **Synora Relay (`ASP.NET Core .NET 10`):** Reverse-proxy `ForwardedHeaders` HTTPS enforcement (`HTTP 426` plaintext rejection), per-IP rate limiting, built-in `--healthcheck` container probe, single-use QR/code pairing with displaced-peer auto-revocation, SHA-256 hashed scoped tokens, transient-failure dedup release for client retries, HTTP/2 APNs ES256 `.p8` provider, and hardened `systemd` / `Caddy` / `Docker Compose` deployment bundle.
- **iOS Companion (`Swift` / `SwiftUI`, Source-Ready):** XcodeGen `project.yml` with shared `Synora` scheme, separate `Debug` (`development`) and `Release` (`production`) APNs entitlements, `Assets.xcassets` (`1024x1024` `AppIcon`), `AVFoundation` QR scanner with Simulator/no-camera fallback, Keychain (`AfterFirstUnlockThisDeviceOnly`), HTTPS-enforced `RelayAPIClient` with `.NET` fractional-second ISO-8601 support, cold-launch notification buffering, tap-to-Inbox detail routing, and persistent local `FileInboxStore` with `.corrupt` recovery.

## Verification & Known Limitations
- **Verified:** Windows (`98/98` tests, `0.2.0.0` MSIX built & registered), Relay (`22/22` tests, `Release` bundle smoke-tested in `Production` mode + local HTTPS/APNs wire E2E), `0` vulnerable NuGet dependencies, `0` secret scan hits.
- **Pending External Cutover (`EXTERNAL_VALIDATION_CHECKLIST.md`):** macOS Xcode compilation & `XCTest` execution (`ios/`), public Linux VPS/DNS deployment, and live Apple `.p8` APNs delivery to a physical iPhone must be completed before promoting the Git baseline to the final `v0.2.0` release tag.
