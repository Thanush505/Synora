# Synora P4.8 — `v0.2.0` Release Artifacts Inventory

## 1. Binary & Package Artifacts (Local Build Outputs — Excluded from Git)

> Binary artifacts are generated locally and excluded via `.gitignore` (`AppPackages/`, `release/**/artifacts/`, `*.msix`, `*.zip`). Checksums are recorded in [`../../release/v0.2.0/SHA256SUMS.txt`](../../release/v0.2.0/SHA256SUMS.txt). **Zero credentials, `.p8` keys, or `.env` secrets are included in any artifact.**

| Artifact | Exact Path | Size (Bytes) | SHA-256 Digest | Status |
|---|---|---|---|---|
| **Windows MSIX Package (`0.2.0.0`, `win-x64`)** | `release/v0.2.0/artifacts/Synora_0.2.0.0_x64.msix` *(copied from `Synora/AppPackages/Synora_0.2.0.0_x64_Test/Synora_0.2.0.0_x64.msix`)* | `66,286,877` | `76b9f7857df8dc42aa824fdf133175f5ac54fb1da3a034b585231e46c3fc86a0` | **Generated & Verified** |
| **Relay Deployment Bundle (`0.2.0`, `net10.0` + `deploy/` templates)** | `release/v0.2.0/artifacts/Synora.Relay_0.2.0_deploy_bundle.zip` | `139,418` | `aec1aa24c54a4c168dc8033b2e62d6d7f45d3bd0b3203c288343b334c315a43e` | **Generated & Smoke-Tested** |
| **iOS Companion Binary (`.app` / `.ipa`)** | *(None — requires macOS + Xcode + Apple Developer signing)* | — | — | **Not Produced (Source-Only in `ios/`)** |

---

## 2. Tracked Release, Configuration & Operational Artifacts

| Category | Exact Path |
|---|---|
| **Release Checksums** | `release/v0.2.0/SHA256SUMS.txt` |
| **Release Notes** | `release/v0.2.0/RELEASE_NOTES.md` |
| **External Validation Checklist** | `release/v0.2.0/EXTERNAL_VALIDATION_CHECKLIST.md` |
| **Relay Production Settings Template** | `relay/deploy/appsettings.Production.json` |
| **Relay Environment Variable Template** | `relay/deploy/.env.example` |
| **Caddy TLS 1.2/1.3 Reverse Proxy Template** | `relay/deploy/Caddyfile.example` |
| **Hardened `systemd` Unit** | `relay/deploy/synora-relay.service` |
| **Production Container & Compose Stack** | `relay/deploy/Dockerfile`, `relay/deploy/docker-compose.production.yml` |
| **Cutover Verification Scripts** | `scripts/macos-bringup-verify.sh`, `scripts/verify-public-relay.ps1` |
| **Setup, Privacy & Troubleshooting Guides** | `docs/WINDOWS_INSTALLATION_GUIDE.md`, `docs/RELAY_DEPLOYMENT_GUIDE.md`, `docs/IOS_SETUP_GUIDE.md`, `docs/USER_AND_PRIVACY_GUIDE.md`, `docs/TROUBLESHOOTING.md` |
