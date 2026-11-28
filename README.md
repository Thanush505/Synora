# Synora (`v0.2.0`)

**Seamlessly connected. Never miss a notification.**

Synora is a privacy-focused Windows 11 notification forwarding ecosystem consisting of:
1. **Synora Desktop (`Synora\`):** Native Windows 11 (`WinUI 3` / `.NET 10` / `MSIX`) app that captures live Windows toast notifications via `UserNotificationListener`, excludes Phone Link, filters per-application (`AllApplications` / `Allowlist` / `Blocklist`), runs in the system tray with dynamic status diagnostics, and forwards via **ntfy** and/or **Synora Relay**.
2. **Synora Relay (`relay\`):** Hardened `ASP.NET Core` (`.NET 10`) relay handling device registration, single-use QR/code pairing, scoped Bearer authentication, reverse-proxy HTTPS enforcement, per-IP rate limiting, built-in `--healthcheck`, `apnsEnvironment` (`sandbox`/`production`) health diagnostics, and `APNs` HTTP/2 delivery.
3. **Synora iOS (`ios\`):** Native `Swift` / `SwiftUI` (iOS 17+) companion app with `AVFoundation` QR scanning, Apple Keychain credential storage, separate `Debug`/`Release` APNs entitlements, notification-tap routing, and a persistent local inbox.

---

## Architecture Overview

`Windows UserNotificationListener` → `NotificationProcessor` + `Phone Link Exclusion` → `NotificationFilteringService` → `ForwardingPolicy` → `NotificationForwardingCoordinator` → (`NtfyDeliveryService` and/or `RelayDeliveryTarget`) → `Synora.Relay` → `Apple APNs` → `Synora iOS` (`UNUserNotificationCenter` + `FileInboxStore`).

---

## Release Status (`v0.2.0` — Release Candidate Approved, External Validation Pending)

| Component | Status | Verification |
|---|---|---|
| **Windows App (`Synora 0.2.0` / `0.2.0.0` MSIX)** | Release-Ready | **98/98** xUnit tests passing; `Release\|x64` MSIX (`66.3 MB`) built & registered with 0 warnings/errors; 0 vulnerable NuGet packages. |
| **Relay (`Synora.Relay 0.2.0`)** | Release-Ready | **22/22** integration tests passing; `Release` deployment bundle (`139 KB`) smoke-tested in `Production` mode; 0 vulnerable NuGet packages. |
| **iOS Companion (`ios/ 0.2.0`)** | Source-Audited RC | 18 `.swift` files, `Debug`/`Release` entitlements, `Assets.xcassets`, and 9 `XCTest` methods prepared; **macOS Xcode build, public VPS cutover, and physical iPhone APNs validation pending**. |

---

## Documentation Index
- [P4.8 Final Release Sign-Off (`v0.2.0`)](docs/P4.8/FINAL_RELEASE_SIGN_OFF.md)
- [P4.8 Release Artifacts & SHA-256 Checksums](docs/P4.8/RELEASE_ARTIFACTS.md)
- [P4.8 Release Validation Matrix](docs/P4.8/RELEASE_VALIDATION_MATRIX.md)
- [P4.8 Security Release Review](docs/P4.8/SECURITY_RELEASE_REVIEW.md)
- [P4.8 Known Issues & Limitations](docs/P4.8/KNOWN_ISSUES_AND_LIMITATIONS.md)
- [v0.2.0 Release Notes](release/v0.2.0/RELEASE_NOTES.md)
- [v0.2.0 External Validation Checklist](release/v0.2.0/EXTERNAL_VALIDATION_CHECKLIST.md)
- [Phase 5 Beta Onboarding Guide](docs/P5/BETA_ONBOARDING_GUIDE.md)
- [Phase 5 Beta Security & Privacy Review](docs/P5/BETA_SECURITY_AND_PRIVACY_REVIEW.md)
- [Phase 5 Beta Feedback & Issue Process](docs/P5/BETA_FEEDBACK_AND_ISSUE_PROCESS.md)
- [Phase 5 Beta Release Readiness](docs/P5/BETA_RELEASE_READINESS.md)
- [Windows Installation Guide](docs/WINDOWS_INSTALLATION_GUIDE.md)
- [Relay Deployment Guide](docs/RELAY_DEPLOYMENT_GUIDE.md)
- [Relay Production Deployment & Operations Guide](docs/P4.5-P4.7/DEPLOYMENT_AND_OPERATIONS_GUIDE.md)
- [iOS Setup Guide](docs/IOS_SETUP_GUIDE.md)
- [User, Privacy & Data Retention Guide](docs/USER_AND_PRIVACY_GUIDE.md)
- [Troubleshooting Guide](docs/TROUBLESHOOTING.md)
- [Automated Testing Guide](TESTING.md)
