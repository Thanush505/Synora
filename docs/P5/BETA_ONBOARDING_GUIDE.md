# Synora Beta Onboarding Guide (`v0.2.0-rc.1`)

## 1. What Synora Does
Synora forwards live Windows 11 toast notifications from your PC to your iPhone (via **Synora Relay + Apple APNs**) and/or an **ntfy** server, while excluding Windows Phone Link and filtering notifications per application.

---

## 2. System Requirements
- **Windows PC:** Windows 11 (Build `19041+`, `x64`) with **Developer Mode** enabled for local MSIX sideloading.
- **Relay Server (for iPhone forwarding):** Linux VPS (or Docker host) with a public HTTPS domain pointing to **Synora Relay (`0.2.0`)** and an Apple Developer APNs `.p8` key.
- **iPhone:** iOS `17.0+` running the signed **Synora** iOS companion app.

---

## 3. Installation

### Windows (`Synora_0.2.0.0_x64.msix`)
1. Enable **Windows Settings → System → For developers → Developer Mode**.
2. Install/register `Synora_0.2.0.0_x64.msix` (or `Add-AppxPackage -Register ...`).
3. Launch **Synora** from the Start Menu and click **Grant Notification Access** when prompted (`UserNotificationListener`).
4. *(Optional)* Under **Startup & Launch Behavior**, enable **Start with Windows**, **Start minimized to system tray**, and **Automatically start capture on launch**.

### Relay & iPhone
- **Relay:** Deploy `Synora.Relay_0.2.0_deploy_bundle.zip` behind Caddy TLS (`docs/P4.5-P4.7/DEPLOYMENT_AND_OPERATIONS_GUIDE.md`) and verify with `.\scripts\verify-public-relay.ps1 -RelayUrl "https://relay.<yourdomain>"`.
- **iPhone:** Build and install `ios/` via Xcode on macOS (`docs/IOS_SETUP_GUIDE.md`) and allow **Notifications** and **Camera** permissions.

---

## 4. Pairing Windows & iPhone
1. On Windows, open **iPhone Companion & Pairing (Relay)**, enter your HTTPS Relay URL (`https://relay.<yourdomain>`), and click **Test Relay**. Confirm it reports `Relay reachable (APNs configured [sandbox|production])`.
2. Click **Pair New iPhone** to display the QR code and 8-character manual backup code (valid for 5 minutes).
3. On iPhone, open the **Pair** tab → **Scan Windows QR Code** (or enter the Relay URL + 8-character code manually if camera access is unavailable).
4. Once both devices show **Paired**, toggle **Forward live notifications to paired iPhone (Relay)** **ON** on Windows.

---

## 5. Notification Filtering & Forwarding
- Only **live** notifications arriving while capture is running are forwarded (existing Action Center history is never replayed).
- **Phone Link** is always excluded.
- Under **Per-Application Filtering**, choose **All Applications**, **Allowlist** (only explicitly allowed apps), or **Blocklist** (all except blocked apps).

---

## 6. Privacy Considerations
- **Zero telemetry:** Synora collects no analytics.
- **Logs:** Windows and Relay logs never record notification titles, bodies, ntfy topics, Bearer tokens, pairing codes, or APNs device tokens.
- **Storage:** Windows tokens use user-scoped DPAPI (`LOCAL=user`); iOS tokens use Apple Keychain (`AfterFirstUnlockThisDeviceOnly`); Relay stores only SHA-256 token hashes and metadata.
- **In Transit:** Notification title, body, and source app name traverse your HTTPS Relay and Apple APNs to reach your iPhone.

---

## 7. Known Beta Limitations
- 1-to-1 pairing: pairing a new iPhone automatically revokes the previous iPhone.
- Notifications arriving while the iOS app is force-closed populate the **Inbox** tab when you tap the banner (silent background inbox sync without tapping is not in `v0.2.0`).
- iOS `Debug` builds use APNs **Sandbox** (`UseSandbox=true`); `Release`/TestFlight builds use APNs **Production** (`UseSandbox=false`).

---

## 8. Troubleshooting, Unpairing & Recovery
- **Relay Unreachable / 426:** Ensure URL starts with `https://` and Caddy TLS is running.
- **APNs Environment Mismatch:** Click **Test Relay** on Windows and verify `[sandbox]` vs `[production]` matches your iOS build type.
- **Unpair / Re-pair:** Click **Disconnect / Revoke** on Windows (or **Disconnect & Unpair** on iPhone). If credentials become out of sync, click **Reset Relay Config** on Windows and pair again.

---

## 9. Submitting Beta Feedback
Follow [`BETA_FEEDBACK_AND_ISSUE_PROCESS.md`](BETA_FEEDBACK_AND_ISSUE_PROCESS.md) — **never** include tokens, `.p8` keys, or private notification contents in bug reports.
