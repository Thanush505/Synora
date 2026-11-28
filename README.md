<div align="center">

<img src="docs/assets/synora-logo-rounded.png" width="112" height="112" alt="Synora Logo" />

# Synora

### **Your Windows 11 Desktop Notifications — Instantly on Your iPhone**

*Seamlessly connected. Zero servers to host. Never miss a build, alert, or message when you step away from your PC.*

<p>
  <a href="https://github.com/Thanush505/Synora/releases/tag/v0.2.0">
    <img src="https://img.shields.io/badge/Release-v0.2.0-6366F1?style=for-the-badge&logo=github&logoColor=white" alt="Release v0.2.0" />
  </a>
  <img src="https://img.shields.io/badge/Windows_11-x64_MSIX-0EA5E9?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/WinUI_3-.NET_10-8B5CF6?style=for-the-badge&logo=dotnet&logoColor=white" alt="WinUI 3 .NET 10" />
  <img src="https://img.shields.io/badge/Push_Route-ntfy.sh-10B981?style=for-the-badge&logo=apple&logoColor=white" alt="ntfy.sh to iPhone" />
  <img src="https://img.shields.io/badge/Tests-105%2F105_Passing-22C55E?style=for-the-badge" alt="105/105 Tests Passing" />
</p>

<p>
  <a href="https://github.com/Thanush505/Synora/releases/tag/v0.2.0"><b>⬇ Download v0.2.0</b></a>
  &nbsp;•&nbsp;
  <a href="#setup"><b>⚡ 5-Minute Setup</b></a>
  &nbsp;•&nbsp;
  <a href="#features"><b>✨ Features</b></a>
  &nbsp;•&nbsp;
  <a href="#architecture"><b>🏗 Architecture</b></a>
  &nbsp;•&nbsp;
  <a href="#docs"><b>📚 Docs</b></a>
</p>

<br />

<img src="docs/assets/synora-pipeline.svg" width="100%" alt="Synora live notification pipeline from Windows 11 to iPhone" />

</div>

<br />

<table>
  <tr>
    <td width="33%" valign="top">
      <h4>⚡ Zero-Server Direct Push</h4>
      <p>Forwards live Windows 11 toasts directly to the free <b>ntfy</b> iOS app over HTTPS — no VPS, domain, Caddy, or Apple Developer account needed.</p>
    </td>
    <td width="33%" valign="top">
      <h4>🛡️ Privacy &amp; DPAPI Security</h4>
      <p>Startup history is never re-sent, Microsoft <b>Phone Link</b> is permanently excluded to prevent echo loops, and optional tokens are encrypted via Windows DPAPI.</p>
    </td>
    <td width="33%" valign="top">
      <h4>🎛️ Modern WinUI 3 Experience</h4>
      <p>Clean dark desktop shell with per-app <b>Allowlist / Blocklist</b> rules, quiet system tray operation, auto-start on login, and live diagnostic logs.</p>
    </td>
  </tr>
</table>

---

<a id="features"></a>

## ✨ Key Features

- **Direct `ntfy.sh` Forwarding (Zero Server Setup):** Push live Windows notifications straight to the official **ntfy** iPhone app over HTTPS (`https://ntfy.sh`) with no VPS, domain, reverse proxy, or Apple Developer account required.
- **Modern WinUI 3 Desktop Interface:** Collapsible sidebar shell with dedicated **Overview**, **Forwarding**, **Capture**, **Applications**, **Activity**, **iPhone Relay**, and **Settings** views.
- **Smart Capture & Per-App Filtering:**
  - **Live-only policy:** Existing Windows notification history loaded on startup is never re-forwarded.
  - **Phone Link excluded:** Notifications mirrored from your phone via Microsoft Phone Link are automatically ignored to prevent echo loops.
  - **Application Filters:** Choose **`All applications`**, **`Allowlist`**, or **`Blocklist`** mode and set per-app `Allow` / `Block` rules as apps are discovered.
- **Security & Resilience:** Optional `ntfy` Bearer tokens are encrypted at rest with **Windows DPAPI (`CurrentUser`)**, redirects are blocked to prevent credential leakage, and transient network/server errors retry automatically (up to 3 attempts with `Retry-After` support).
- **Quiet System Tray Operation:** Native Win32 tray icon with live status tooltips, close-to-tray, single-instance foreground restore, **Start with Windows**, **Start minimized to tray**, and **Automatically start notification capture**.

---

## 📋 Prerequisites

- **Windows PC:** Windows 11 (`x64`, Build `19041+`; tested on Build `26200`) with **Developer Mode** enabled (**Settings → System → For developers → Developer Mode** — required for unsigned developer MSIX packages).
- **iPhone:** Official **[ntfy](https://apps.apple.com/app/ntfy/id1625396347)** app from the iOS App Store (free).
- *(If building from source)* **[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)** (`10.0.404+`).

---

<a id="setup"></a>

## ⚡ Step-by-Step Setup Guide

### 1. Install Synora on Windows 11

#### Option A — Install from the GitHub Release (`.msix`)
1. Enable **Developer Mode** in **Windows Settings → System → For developers**.
2. Download `Synora_0.2.0.0_x64.msix` from the [**`v0.2.0` Releases page**](https://github.com/Thanush505/Synora/releases/tag/v0.2.0).
3. Open **PowerShell** in your Downloads folder and register/install the unsigned developer package:
   ```powershell
   Add-AppxPackage -Path .\Synora_0.2.0.0_x64.msix -AllowUnsigned
   ```
   *(If your Windows build requires unpacked manifest registration instead, extract the `.msix` archive to a permanent folder such as `$env:LOCALAPPDATA\SynoraApp` and run `Add-AppxPackage -Register "$env:LOCALAPPDATA\SynoraApp\AppxManifest.xml"`.)*

#### Option B — Build & Register from Source
```powershell
git clone https://github.com/Thanush505/Synora.git
cd Synora

dotnet build .\Synora.sln -c Release -p:Platform=x64
Add-AppxPackage -Register ".\Synora\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\AppxManifest.xml" -ForceApplicationShutdown
```

---

### 2. Subscribe to a Topic on Your iPhone

1. Open the **ntfy** app on your iPhone and tap **`+`** (*Subscribe to topic*).
2. Enter a **unique, hard-to-guess topic name** (`1–64` letters, numbers, `-`, or `_`, e.g., `synora-alerts-9f4k2m8x`).
   > **Privacy tip:** Public topics on `https://ntfy.sh` without authentication act like shared secret URLs — pick a random topic suffix so others cannot guess it, or use a reserved topic with a Bearer token.
3. Keep the default server `https://ntfy.sh`, tap **Subscribe**, and allow iOS notifications when prompted.

---

### 3. Configure Synora on Windows

1. Launch **Synora** from the Windows Start Menu.
2. **Grant Notification Permission (**`Capture` **tab):**
   - Open **Capture** in the left sidebar (or use the hero button on **Overview**).
   - Click **Grant Notification Access** and allow Synora in the Windows permission prompt until the badge shows **`Access Granted`**.
3. **Configure `ntfy.sh` Delivery (**`Forwarding` **tab):**
   - Open **Forwarding** in the left sidebar.
   - **ntfy Server URL:** `https://ntfy.sh`
   - **Topic Name:** Enter the **exact topic name** you subscribed to on your iPhone (only the topic name, *not* the full URL).
   - **Authentication Mode:** Leave as **`None`** for standard topics, or select **`Bearer Token`** to store an encrypted access token via Windows DPAPI.
   - Click **Save Configuration**.
   - Toggle **Forward live Windows notifications via ntfy** to **`Enabled`** (status pill turns **`Active`**).
   - Click **Send Test Notification** — verify the test alert arrives on your iPhone!
4. **Start Listening (**`Capture` **tab):**
   - Open **Capture** (or use **Quick Actions** on **Overview**) and click **Start Capture** so the engine status turns **`Running`**.
5. **Enable Hands-Free Background Startup (**`Settings` **tab — Recommended):**
   - Open **Settings** in the left sidebar and enable:
     - **Start Synora with Windows**
     - **Start minimized to tray**
     - **Automatically start notification capture**
   - Closing the Synora window keeps it running quietly in the Windows system tray; to quit completely, right-click the tray icon and select **Exit**.

---

### 4. Customize Application Filters (Optional)

Open **Applications** in the left sidebar once notifications have been observed:
- **All applications (Default):** Forwards notifications from all eligible Windows apps (Phone Link is always excluded).
- **Allowlist:** Only forwards apps explicitly marked **Allow**.
- **Blocklist:** Forwards all apps except those marked **Block**.

---

<a id="architecture"></a>

## 🏗 Architecture Overview

### Direct `ntfy.sh` Route (Primary)
```text
Windows 11 Toast Notification
  → NotificationCaptureService (UserNotificationListener)
  → NotificationProcessor + Phone Link Exclusion
  → NotificationFilteringService (All / Allowlist / Blocklist)
  → ForwardingPolicy (Live-Only + Deduplication)
  → NotificationForwardingCoordinator (Async Non-Blocking + 3x Backoff)
  → NtfyDeliveryService (HTTPS POST https://ntfy.sh/)
  → Official ntfy App on iPhone
```

### Repository Structure
| Path | Description |
|---|---|
| `Synora/` | Windows 11 desktop application (`WinUI 3`, `.NET 10`, `MSIX`) |
| `Synora.Tests/` | `105` xUnit unit & Windows DPAPI tests (`dotnet test .\Synora.sln -p:Platform=x64`) |
| `relay/` | Optional self-hosted `ASP.NET Core` (`.NET 10`) Relay (`22` integration tests + `Caddy`/`systemd`/`Docker` templates) |
| `ios/` | Optional native `SwiftUI` (iOS 17+) companion app source for custom Relay + APNs pairing |
| `docs/` & `TESTING.md` | Architecture, installation, privacy, Relay deployment, troubleshooting, and automated testing guides |

---

<a id="docs"></a>

## 📚 Documentation
- [Windows Installation Guide](docs/WINDOWS_INSTALLATION_GUIDE.md)
- [User, Privacy & Data Retention Guide](docs/USER_AND_PRIVACY_GUIDE.md)
- [Troubleshooting Guide](docs/TROUBLESHOOTING.md)
- [Automated Testing Guide](TESTING.md)
- [Optional Relay Deployment Guide](docs/RELAY_DEPLOYMENT_GUIDE.md)
- [Optional iOS Companion Setup Guide](docs/IOS_SETUP_GUIDE.md)
- [v0.2.0 Release Notes](release/v0.2.0/RELEASE_NOTES.md)
