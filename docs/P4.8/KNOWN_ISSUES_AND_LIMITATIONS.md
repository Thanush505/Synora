# Synora P4.8 — Known Issues, Limitations & Residual Risks (`v0.2.0`)

## 1. External Validation Blockers (Pending Hardware, Cloud & Credentials)
1. **iOS App Uncompiled & Unsigned on Windows Host (`EXT-01`):**
   - `ios/` (`18` Swift files, `project.yml`, `Info.plist`, `Synora.entitlements`, `SynoraRelease.entitlements`, `Assets.xcassets`) was authored and statically audited on Windows 11. Compilation, `XCTest` execution (`9` unit tests), Simulator testing, and physical-device signing must be run on macOS via `scripts/macos-bringup-verify.sh`.
2. **Live Apple APNs Delivery Unverified Against Apple Servers (`EXT-02`):**
   - `ApnsDownstreamDeliveryProvider`, `ApnsJwtTokenProvider`, and `ApnsPayloadMapper` were verified via unit tests and a live local wire listener (`AcceptedByApns`), but live push submission to `api.sandbox.push.apple.com` / `api.push.apple.com` requires an Apple Developer `.p8` Auth Key, `TeamId`, `KeyId`, and a physical iPhone device token.
3. **Public Relay Hosting Not Provisioned (`EXT-03`):**
   - `Synora.Relay` production artifacts (`systemd`, `Caddyfile.example`, `Dockerfile`, `docker-compose.production.yml`) were verified locally in `Production` mode, but external network reachability and public Let's Encrypt TLS require deploying to a user-owned VPS and domain.

---

## 2. Architectural & MVP Design Boundaries
1. **Single-Node JSON Relay Store (`JsonFileRelayStore`):**
   - Designed for personal or small self-hosted single-instance deployments (`/var/lib/synora-relay/relay-state.json` with atomic `.tmp` replacement and `.corrupt` backup). Horizontal multi-node scaling and distributed rate limiting are out of MVP scope and would require SQLite/PostgreSQL + Redis.
2. **Developer-Mode / Sideloaded Windows MSIX Signing:**
   - `Synora_0.2.0.0_x64.msix` is generated with `AppxPackageSigningEnabled=False` (`Publisher="CN=SynoraDev"`) for Windows 11 Developer Mode registration or user-supplied code-signing certificate signing. Public distribution outside Developer Mode requires signing with a trusted Authenticode certificate or Microsoft Store submission.
3. **iOS Foreground/Background Delivery Semantics:**
   - APNs HTTP `200` (`AcceptedByApns`) indicates Apple accepted the push for delivery, not guaranteed immediate display (subject to iOS Low Power Mode, Focus/Do Not Disturb, connectivity, and APNs coalescing).
   - Notifications delivered while the app is terminated populate `InboxView` when tapped (via cold-launch buffering in `NotificationManager`); silent background inbox pre-population without user tap would require a future `UNNotificationServiceExtension` + shared App Group container (`Post-MVP`).
4. **1-to-1 Pairing Topology:**
   - MVP pairs one Windows PC with one active iPhone at a time; pairing a new iPhone automatically revokes the previously paired iPhone (`SEC-P4-01`).
