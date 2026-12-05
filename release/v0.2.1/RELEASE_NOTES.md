# Synora `v0.2.1`

**Version:** `0.2.1` (`0.2.1.0` Windows x64 MSIX)

Synora `v0.2.1` fixes per-application blocking UX in **All applications** mode and bundles the notification delivery reliability upgrades from `main` into a fresh Windows 11 `x64` MSIX release.

---

## What's Changed in `v0.2.1`

- **Immediate One-Click Application Blocking:** Clicking **Block** on any discovered app (such as WhatsApp) while `Filtering Mode` is set to **All applications** now atomically saves the block rule **and** switches `Filtering Mode` to **Blocklist** immediately, excluding that app while all other eligible apps continue forwarding.
- **Unambiguous Application Filter Status Badges:** Replaced misleading `"Blocked rule saved • Forwards"` text with semantic color-coded status pills (`Blocked • Notifications excluded` in red vs. `Default • Forwards` / `Allowed • Forwards` in green, and `Forwards • All Apps mode (rule inactive)` if manually switched back to All applications) plus clear mode-change confirmation banners.
- **Notification Delivery Reliability Improvements:**
  - Bounded FIFO delivery queue (`256` capacity, `4` concurrent senders) with explicit overflow reporting and clean shutdown draining.
  - Content-aware live-update forwarding (`NotificationUpdated` events carrying updated toast text on reused Windows `NotificationId`s now forward while true duplicates remain suppressed).
  - Expanded 5-attempt retry schedule (`1s, 2s, 4s, 8s` + bounded jitter, `Retry-After` up to `30s`) and `50ms` `GetNotification` race recovery + `Visual.Bindings[0]` text extraction fallback.
- **Automated Verification:** `107/107` xUnit tests passing (`0` warnings, `0` errors).

---

## Release Assets & SHA-256 Checksums

| Asset | Size (Bytes) | SHA-256 |
|---|---|---|
| `Synora_0.2.1.0_x64.msix` | `66,323,195` | `1e411eac4b0c40636b764b379be42ee754a09ba64c5fae9b3f83e8aeadd27069` |
| `SHA256SUMS.txt` | — | Checksum manifest |
