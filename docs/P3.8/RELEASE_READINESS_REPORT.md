# Synora P3.8 / P4.8 — Release Readiness Summary (`v0.2.0`)

**Final P4.8 Decision:** **Option B — RELEASE CANDIDATE APPROVED, EXTERNAL VALIDATION PENDING**  
*(See [FINAL_RELEASE_SIGN_OFF.md](../P4.8/FINAL_RELEASE_SIGN_OFF.md) and [RELEASE_VALIDATION_MATRIX.md](../P4.8/RELEASE_VALIDATION_MATRIX.md) for the authoritative P4.8 release audit).*

## 1. Readiness Matrix

| Area | Classification | Evidence / Notes |
|---|---|---|
| **Windows App & MSIX (`0.2.0.0`)** | **Verified** | **98/98** `Synora.Tests` passing; `Release\|x64` MSIX (`0` warnings/errors) registered; `0` vulnerable NuGet packages; `STALE_0_1_0_HITS=0`. |
| **Relay Backend & Deploy Bundle (`0.2.0`)** | **Verified (Local Prod HTTPS)** | **22/22** `Synora.Relay.Tests` passing; `Synora.Relay_0.2.0_deploy_bundle.zip` generated & smoke-tested; `0` vulnerable NuGet packages. |
| **Relay APNs Wire Protocol** | **Verified (Local Wire) / Live Blocked** | ES256 `.p8` JWT, 4,096B truncation, and `/3/device/<token>` wire envelope verified; live Apple `api.push.apple.com` pending real `.p8` key. |
| **iOS App (`ios/ 0.2.0`)** | **Prepared / Blocked on macOS** | 18 `.swift` files, `Debug`/`Release` entitlements, `Assets.xcassets`, 9 `XCTest` methods, and `scripts/macos-bringup-verify.sh` prepared. |
| **Public VPS Hosting & Physical iPhone E2E** | **Pending External Cutover** | Tracked by [`../../release/v0.2.0/EXTERNAL_VALIDATION_CHECKLIST.md`](../../release/v0.2.0/EXTERNAL_VALIDATION_CHECKLIST.md) before tagging `v0.2.0`. |
