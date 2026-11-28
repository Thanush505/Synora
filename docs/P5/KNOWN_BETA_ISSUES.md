# Synora — Known Beta Issues & Limitations (`v0.2.0-rc.1`)

1. **External Validation Gates Incomplete (`BETA-EXT-01..03`):**
   - **macOS/Xcode:** `ios/` has not been compiled, signed, or executed via `XCTest`/`Simulator`/iPhone yet.
   - **Apple APNs:** Live `api.sandbox.push.apple.com` / `api.push.apple.com` delivery has not been tested with a real `.p8` key.
   - **Public Relay Hosting:** `Synora.Relay` has not yet been deployed to a public Linux VPS with a real DNS domain and Let's Encrypt certificate.
2. **Terminated iOS App Inbox Sync (`BETA-ARCH-01`):**
   - When the iOS app is terminated, notifications appear as system APNs banners and are ingested into `InboxView` when the user taps the banner. Silent background inbox population without tapping requires a future `UNNotificationServiceExtension` + App Group container.
3. **Single-Node Relay Store & 1-to-1 Pairing (`BETA-ARCH-02`):**
   - `JsonFileRelayStore` targets personal/single-VPS deployments; pairing a second iPhone automatically revokes the first iPhone.
4. **Windows Developer Mode Sideloading (`BETA-PKG-01`):**
   - `Synora_0.2.0.0_x64.msix` is unsigned (`CN=SynoraDev`) for Developer Mode installation until signed with a trusted certificate or distributed via Microsoft Store.
