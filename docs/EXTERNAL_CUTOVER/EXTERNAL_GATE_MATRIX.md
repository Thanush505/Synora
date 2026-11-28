# Synora — Consolidated External Gate Matrix (`v0.2.0`)

Allowed statuses: `Complete — Verified`, `Complete — Prepared`, `In Progress`, `Blocked`, `Not Started`, `Not Tested`.

| Gate | Requirement | Status | Evidence | Next Action |
|---|---|---|---|---|
| **EXT-01** | macOS / Xcode / XcodeGen | **Blocked** | Windows 11 host (`sw_vers`, `xcodebuild`, `xcodegen`, `swift` = `NOT_FOUND`); `scripts/macos-bringup-verify.sh` & runbook prepared. | Run `./scripts/macos-bringup-verify.sh` on macOS 14.5+ with Xcode 15.4+/16+. |
| **EXT-02** | Apple Developer Membership | **Blocked** | No Apple Developer account / Team ID present (`ENV_PRESENT_APPLE_TEAM_ID=False`). | Sign in to paid Apple Developer Program and record 10-char Team ID. |
| **EXT-02A** | iOS Signing & Provisioning | **Blocked** | `project.yml` (`CODE_SIGN_STYLE: Automatic`), `Synora.entitlements` (`Debug`), `SynoraRelease.entitlements` (`Release`) prepared. | Configure `DEVELOPMENT_TEAM` and unique Bundle ID in Xcode on macOS. |
| **EXT-02B** | Real APNs Credentials (`.p8`) | **Blocked** | `WORKSPACE_P8_FILES=0`, `ENV_PRESENT_Relay__Apns__*=False`; Relay ES256 JWT/payload code unit-tested. | Create APNs `.p8` key in Apple Developer Portal; provision outside git on VPS. |
| **EXT-02C** | Physical iPhone Validation | **Blocked** | USB iPhone detected on Windows (`CONNECTED_IPHONE_USB_COUNT=1`), but signing/install requires macOS + Xcode. | Enable Developer Mode on iPhone, install signed app from Xcode, run checklist. |
| **EXT-03** | Linux VPS Host & SSH | **Blocked** | `ENV_PRESENT_SYNORA_VPS_HOST=False`, `SSH_CONFIG_EXISTS=False`. | Provision Ubuntu 24.04 / Debian 12 VPS with SSH key auth and UFW firewall. |
| **EXT-03A** | Domain & DNS (`A`/`AAAA`) | **Blocked** | `ENV_PRESENT_SYNORA_DOMAIN=False`, `ENV_PRESENT_SYNORA_RELAY_URL=False`. | Point `relay.<yourdomain>` DNS `A`/`AAAA` record to VPS public IP. |
| **EXT-03B** | Public HTTPS (Let's Encrypt) | **Blocked** | `Caddyfile.example` & `Caddyfile.docker.example` prepared; local CA TLS verified only. | Start Caddy on VPS ports `80`/`443` and verify with `verify-public-relay.ps1`. |
| **EXT-03C** | Public Relay Deployment | **Blocked** | `Synora.Relay_0.2.0_deploy_bundle.zip` (`141,103`B, dev config stripped) & Docker Compose stack prepared (`172.30.240.2/32` pinned). | Deploy bundle or Docker Compose on VPS and confirm `/health` `apnsConfigured: true`. |
| **EXT-E2E** | Real End-to-End Delivery | **Not Tested** | Depends on `EXT-01`, `EXT-02`, and `EXT-03`. | Execute physical Windows → Public Relay → Apple APNs → iPhone walkthrough. |
