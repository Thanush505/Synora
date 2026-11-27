# Synora Windows Installation & Setup Guide (`v0.2.0`)

## Requirements
- **OS:** Windows 11 (Build `19041+`; verified on Windows 11 Build `26200`).
- **Developer Mode (for local MSIX registration):** Enabled in **Windows Settings → System → For developers**.
- **Build Toolchain (if building from source):** `.NET 10 SDK` (`10.0.404+`).

## Installation (Local MSIX Package)
1. Build or locate `Synora\AppPackages\Synora_0.2.0.0_x64_Test\Synora_0.2.0.0_x64.msix` (or register the unpacked Release `AppxManifest.xml` in Developer Mode):
   ```powershell
   Add-AppxPackage -Register "Synora\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\AppxManifest.xml" -ForceApplicationShutdown
   ```
2. Launch **Synora** from the Start Menu (`v0.2.0`).
3. On first launch, click **Grant Notification Access** when prompted by Windows (`UserNotificationListener`).

## Configuring ntfy or Synora Relay
- **ntfy:** Enter Server URL (e.g. `https://ntfy.sh`), Topic, optional Bearer token (saved via Windows DPAPI), toggle **Forward live Windows notifications** ON, and click **Save Configuration**.
- **Synora Relay + iPhone Pairing:**
  1. Verify your deployed HTTPS Relay first if desired: `.\scripts\verify-public-relay.ps1 -RelayUrl "https://relay.yourdomain.example"`.
  2. Enter your Relay URL (`https://relay.yourdomain.example`, or `http://127.0.0.1:5080` for local dev), and click **Test Relay** — Synora displays `Relay reachable (APNs configured [sandbox|production])`.
  3. Click **Pair New iPhone**, scan the displayed QR code (or enter the 8-character manual code) in Synora iOS, and enable **Forward live notifications to paired iPhone (Relay)**.

## Uninstallation
- Right-click **Synora** in the Windows Start Menu → **Uninstall** (or `Remove-AppxPackage` in PowerShell). All `LocalFolder\config\` DPAPI credentials and settings are removed with the package unless `-PreserveApplicationData` is specified.
