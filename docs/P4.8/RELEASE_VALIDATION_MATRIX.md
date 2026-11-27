# Synora P4.8 — Release Validation Matrix (`v0.2.0`)

Allowed evidence classifications: `Actually executed`, `Automated test verified`, `Build verified`, `Log verified`, `Inspected only`, `Prepared only`, `Blocked`, `Not tested`.

| Subsystem / Requirement | Classification | Evidence Summary |
|---|---|---|
| **Version Consistency (`0.2.0` / `0.2.0.0`)** | **Actually executed** | Source scan confirmed `STALE_0_1_0_HITS=0` after aligning `AppMetadata.cs` and `NtfyDeliveryService.cs`. |
| **Windows `Release\|x64` Solution & MSIX Build** | **Build verified** | `dotnet build -c Release -p:Platform=x64 -p:GenerateAppxPackageOnBuild=true`: `0` warnings, `0` errors (`17.90 s`). |
| **Windows MSIX Developer Mode Registration** | **Actually executed** | `Add-AppxPackage -Register` -> `Synora.Desktop_0.2.0.0_x64__evxhchxrf2c1g` (`STATUS=Ok`). |
| **Windows Capture, Normalization & Phone Link Exclusion** | **Automated test verified** | `NotificationProcessorTests` + `ForwardingPolicyAndDeliveryTests` passing in `Synora.Tests` (`98/98`). |
| **Windows Per-App Filtering (`All` / `Allowlist` / `Blocklist`)** | **Automated test verified** | `NotificationFilteringServiceTests` passing. |
| **Windows ntfy & Relay Bounded Retry + Dedup** | **Automated test verified** | `NtfyRetryResilienceTests`, `CoordinatorRetryLifecycleTests`, and `RelayConnectivityAndPairingTests` passing. |
| **Windows DPAPI Token Storage (`ntfy` & `relay`)** | **Automated test verified** | `CredentialStoreBoundaryTests` (including `[Trait("Category","WindowsDpapi")]`) passing. |
| **Windows Startup, Launch-to-Tray & Tray Diagnostics** | **Automated test verified** | `LaunchBehaviorAndStartupTests` + `TrayStatusAndDiagnosticsTests` passing. |
| **Relay `Release` Publish & Bundle Smoke Test** | **Build verified** + **Actually executed** | `dotnet publish -c Release` succeeded; smoke test verified `HTTP 426` on plaintext, `HTTP 200` on `X-Forwarded-Proto: https`, and `--healthcheck` exit `0`. |
| **Relay Auth, Rate Limiting, Pairing, Rotation & Revocation** | **Automated test verified** + **Log verified** | `Synora.Relay.Tests` (`22/22`) + live out-of-process TLS E2E verified (`201`, `200`, `409` replay, `401` revoked, `429` rate limit). |
| **Relay Persistence Across Process Restart & Corrupt Backup** | **Actually executed** + **Automated test verified** | Survived process restart in `Production` mode; `.corrupt` backup tested. |
| **Relay APNs JWT, 4,096B Truncation & Local Wire Envelope** | **Automated test verified** + **Log verified** | ES256 JWT + `411B` `/3/device/<REDACTED_TOKEN>` wire payload verified (`AcceptedByApns`). |
| **NuGet Dependency Vulnerability Audit (4 C# Projects)** | **Actually executed** | `dotnet list package --vulnerable` -> `0` vulnerable packages across all projects. |
| **Repository & Runtime Secret / Content Leak Scan** | **Actually executed** | `SECRET_SCAN_HITS=0`; zero token/content leaks in `relay-state.json` or logs. |
| **iOS Swift Source, Entitlements, Assets & `project.yml`** | **Inspected only** + **Prepared only** | 18 `.swift` files, `Debug`/`Release` entitlements, `Assets.xcassets`, and `macos-bringup-verify.sh` prepared. |
| **iOS Xcode Compilation, `XCTest` (9 tests) & Simulator** | **Blocked** / **Not tested** | Requires macOS + Xcode 15.4+/16+ + XcodeGen. |
| **Public VPS Hosting, DNS & Let's Encrypt TLS** | **Blocked** / **Not tested** | Requires user Linux VPS + public domain (`verify-public-relay.ps1` prepared). |
| **Live Apple APNs (`.p8`) & Physical iPhone E2E** | **Blocked** / **Not tested** | Requires paid Apple Developer account + `.p8` key + signed physical iPhone. |
