# Synora — External Bring-Up Validation Matrix

Classifications: `Actually executed`, `Automated test verified`, `Log verified`, `Public infrastructure verified`, `Physical device verified`, `Inspected only`, `Prepared only`, `Blocked`.

| Area / Check | Classification | Evidence & Notes |
|---|---|---|
| **Windows Build & `0.2.0.0` MSIX Registration** | **Actually executed** | `Release\|x64` `0` warnings/errors; registered `Synora.Desktop_0.2.0.0_x64__evxhchxrf2c1g`. |
| **Windows Pipeline, Filtering, Retry, DPAPI & Relay-Only Dedup** | **Automated test verified** | `Synora.Tests`: **98/98 passed** (`333 ms`). |
| **Relay Endpoints, Auth, Rate Limits, Displaced-Peer Revoke & Retry Dedup Release** | **Automated test verified** | `Synora.Relay.Tests`: **22/22 passed** (`1 s`). |
| **Production-Mode Relay HTTPS, `426` Block, `X-Forwarded-Proto`, Restart & `--healthcheck`** | **Actually executed** + **Log verified** | Out-of-process `Synora.Relay.dll` verified via `curl.exe --cacert` & `--healthcheck` (`exit 0` / `exit 1`). |
| **Relay APNs ES256 JWT, 4,096B Truncation & `/3/device/<token>` Wire Envelope** | **Automated test verified** + **Log verified** | `ApnsProviderAndPayloadTests` + live local APNs wire listener (`411` bytes, `AcceptedByApns`). |
| **Zero Secret / Content Leakage in Repo, Logs & `relay-state.json`** | **Actually executed** | `E2E_STATE_AND_LOGS_SECRET_OR_CONTENT_LEAK=False`; `SECRET_SCAN_HITS=0`. |
| **iOS Source, `project.yml`, Debug/Release Entitlements & `Assets.xcassets`** | **Inspected only** + **Prepared only** | 18 `.swift` files + XML/JSON manifests validated statically on Windows 11. |
| **Turnkey Cutover Scripts (`macos-bringup-verify.sh`, `verify-public-relay.ps1`)** | **Prepared only** | Ready for macOS & public VPS cutover. |
| **macOS Xcode Project Generation, Compilation, `XCTest` & Simulator** | **Blocked** | Requires macOS + Xcode 15.4+/16+ + XcodeGen. |
| **Apple Developer Signing & Real APNs `.p8` Credentials** | **Blocked** | Requires paid Apple Developer `TeamId`, `KeyId`, and `.p8` key. |
| **Public VPS Deployment, DNS & Public CA Let's Encrypt TLS** | **Blocked** *(0 items `Public infrastructure verified`)* | Requires user VPS + SSH access + public domain. |
| **Physical iPhone Pairing, Live Apple APNs Push & Banner/Tap/Inbox** | **Blocked** *(0 items `Physical device verified`)* | Requires macOS signed install onto physical iPhone + public HTTPS Relay + real `.p8` key. |
