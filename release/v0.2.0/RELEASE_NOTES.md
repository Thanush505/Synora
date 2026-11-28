# Synora `v0.2.0`

**Version:** `0.2.0` (`0.2.0.0` Windows x64 MSIX)

Synora `v0.2.0` delivers live Windows 11 toast notification forwarding directly to iPhone via **`ntfy.sh`** inside a completely redesigned WinUI 3 desktop experience, alongside optional self-hosted `Synora.Relay` + iOS companion components.

---

## Highlights

- **Redesigned WinUI 3 Desktop Experience:** Multi-page charcoal/graphite & coral-orange desktop shell featuring a custom title bar, collapsible sidebar navigation with live engine/delivery status indicators, and dedicated **Overview**, **Forwarding**, **Capture**, **Applications**, **Activity**, **iPhone Relay**, and **Settings** views.
- **Direct `ntfy.sh` Forwarding to iPhone:** Zero-VPS, zero-Relay direct delivery to `https://ntfy.sh` (or custom ntfy servers) with configurable topics, optional Windows DPAPI-encrypted Bearer token authentication, redirect credential-leak protection, and 3-attempt bounded exponential retry (`Retry-After` aware).
- **Windows Notification Capture & Smart Filtering:** Live-only `UserNotificationListener` monitoring (startup history is never re-forwarded), automatic **Phone Link** exclusion, AUMID discovery, searchable per-application rules, and **`AllApplications`**, **`Allowlist`**, and **`Blocklist`** modes.
- **System Tray, Startup & Diagnostics:** Native Win32 system tray icon with privacy-safe live tooltips, close-to-tray, single-instance foreground activation, `Start with Windows` (`StartupTask`), `Start minimized to tray`, `Automatically start notification capture`, and a structured diagnostic log viewer with one-click clipboard export.
- **Optional `Synora.Relay` & iOS Companion (Source / Self-Hosted):** Hardened `ASP.NET Core` (`.NET 10`) Relay deployment bundle (`systemd`, `Caddy`, `Docker Compose`) and native `SwiftUI` (`ios/`) source for optional custom APNs pairing.

---

## Release Assets & SHA-256 Checksums

| Asset | Size (Bytes) | SHA-256 |
|---|---|---|
| `Synora_0.2.0.0_x64.msix` | `66,317,629` | `22e0cb480a4d31ce145dcd8e7448412d105901c7f390174be48b5a4b9740f1b4` |
| `Synora.Relay_0.2.0_deploy_bundle.zip` | `141,103` | `f0578544b4b4971f3dca02a6455e6097c010c6e1429e11e600a17b4dff036510` |
| `SHA256SUMS.txt` | — | Checksum manifest |

---

## Quick Start (Direct `ntfy.sh` to iPhone)

1. Install `Synora_0.2.0.0_x64.msix` on Windows 11 (`x64`) — see [`docs/WINDOWS_INSTALLATION_GUIDE.md`](https://github.com/Thanush505/Synora/blob/v0.2.0/docs/WINDOWS_INSTALLATION_GUIDE.md) if installing an unsigned developer MSIX.
2. Install the official **ntfy** app from the iOS App Store and subscribe to a unique, hard-to-guess topic name.
3. Open **Synora** → grant **Windows Notification Access** → open **Forwarding**, enter `https://ntfy.sh` and the exact same **Topic Name**, click **Save Configuration**, enable **Forward live Windows notifications**, and click **Send Test Notification**.
4. Start the **Capture** engine (and optionally enable **Start Synora with Windows**, **Start minimized to tray**, and **Automatically start notification capture** in **Settings**).
