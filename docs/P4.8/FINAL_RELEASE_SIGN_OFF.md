# Synora P4.8 — Final MVP `v0.2.0` Release Sign-Off

## 1. Formal Release Decision
**Option B — RELEASE CANDIDATE APPROVED, EXTERNAL VALIDATION PENDING**

### Justification
1. **Windows Desktop (`0.2.0` / `0.2.0.0` MSIX) is Release-Ready:** Builds cleanly in `Release|x64` (`0` warnings, `0` errors), registers in Windows 11 Developer Mode (`Synora.Desktop_0.2.0.0_x64__evxhchxrf2c1g`), passes **98/98** xUnit tests, has `0` vulnerable NuGet dependencies, and aligns all version metadata (`AppMetadata.ReleaseVersion = "0.2.0"` across display strings and `User-Agent` headers).
2. **Synora Relay (`0.2.0`) is Release-Ready:** Publishes cleanly in `Release` (`0` warnings, `0` errors), passes **22/22** integration tests, has `0` vulnerable NuGet dependencies, and passed live out-of-process `ASPNETCORE_ENVIRONMENT=Production` verification (`HTTP 426` plaintext block, `X-Forwarded-Proto: https`, CA-verified TLS, `--healthcheck` exit `0`/`1`, `apnsEnvironment` diagnostics, QR/manual pairing, replay block, displaced-peer revocation, process restart persistence, transient APNs retry dedup release, and zero secret/content leakage).
3. **Why Option A (`RELEASE APPROVED`) Is Withheld:** Consistent with engineering integrity, full production approval and the final `v0.2.0` Git tag are withheld until the external bring-up gates are executed on real Apple/cloud infrastructure:
   - macOS + Xcode compilation, signing, and `XCTest` execution (`9` prepared tests) for `ios/`.
   - Public DNS/VPS deployment of `Synora.Relay` with Let's Encrypt TLS.
   - Real Apple Developer `.p8` APNs credentials and physical iPhone end-to-end notification delivery, banner display, cold-launch tap routing, and Inbox verification.

---

## 2. Version Consistency Sign-Off (`0.2.0`)

| Component / File | Verified Version |
|---|---|
| `Synora/Synora.csproj` (`<Version>`) | `0.2.0` |
| `Synora/Package.appxmanifest` (`Identity Version`) | `0.2.0.0` |
| `Synora/Configuration/AppMetadata.cs` (`ReleaseVersion`) | `0.2.0` |
| `NtfyDeliveryService` & `RelayDeliveryService` (`User-Agent`) | `Synora/0.2.0` |
| `relay/src/Synora.Relay/Synora.Relay.csproj` (`<Version>`) | `0.2.0` |
| `ios/project.yml` (`MARKETING_VERSION` / `CURRENT_PROJECT_VERSION`) | `0.2.0` / `1` |
| `ios/Synora/Info.plist` (`CFBundleShortVersionString` / `CFBundleVersion`) | `$(MARKETING_VERSION)` (`0.2.0`) / `$(CURRENT_PROJECT_VERSION)` (`1`) |

---

## 3. Git & Tagging Sign-Off
- **Repository Baseline:** Initialized clean Git repository on branch `main` with hardened `.gitignore` (excluding `bin/`, `obj/`, `AppPackages/`, `release/**/artifacts/`, `*.msix`, `*.zip`, `*.p8`, `*.dpapi`, `*.pfx`, `*.cer`, `.env`, `*.env`, logs, and runtime state).
- **Final Tag (`v0.2.0`):** **Not created** (held until external macOS/VPS/APNs/iPhone validation passes).
- **Candidate Tag Policy:** Commit baseline prepared as `v0.2.0-rc.1` candidate state; promote to annotated tag `v0.2.0` only after completing [`../../release/v0.2.0/EXTERNAL_VALIDATION_CHECKLIST.md`](../../release/v0.2.0/EXTERNAL_VALIDATION_CHECKLIST.md).
