# Synora — Physical Windows ↔ iPhone Pairing Report (P4.6 / External Bring-Up)

## 1. Execution Status
- **Windows Application (`Synora.Desktop` `0.2.0.0`):** **Installed & Verified** on Windows 11 (`Synora.Desktop_0.2.0.0_x64__evxhchxrf2c1g`, `98/98` automated tests passing, updated to display `APNs configured [sandbox|production]` and detect peer revocation via `GET /api/v1/devices/paired`).
- **Out-of-Process HTTPS Pairing Protocol (QR + Manual Code + Replay + Lockout + Revocation + Restart):** **Verified** against `Production`-mode `Synora.Relay` (`22/22` Relay tests + live HTTPS E2E).
- **Physical iPhone Camera QR Scan & On-Device Keychain Pairing:** **Blocked** — although USB iPhone PnP nodes were detected on Windows (`CONNECTED_IPHONE_USB_COUNT=4`), building, signing, and installing the Swift iOS companion app onto the iPhone requires macOS + Xcode + an Apple Developer Team ID (`P4.1–P4.4`), plus a network-reachable HTTPS Relay (`P4.5`).

---

## 2. Pairing Matrix Breakdown

| Pairing Check | Local HTTPS / Automated | Physical iPhone + Public Relay |
|---|---|---|
| Windows Relay URL HTTPS normalization & health (`apnsEnvironment`) | **Verified** | **Blocked (Needs Public Relay URL)** |
| Windows device registration & DPAPI token storage (`relay-token.dpapi`) | **Verified** | **Ready on Installed `0.2.0.0` MSIX** |
| QR URI (`synora://pair?...`) & `QRCoder` PNG rendering | **Verified** | **Ready on Installed `0.2.0.0` MSIX** |
| Physical iPhone camera QR scan (`QrScannerView`) | **Source Audited** | **Blocked (Needs macOS Xcode Install)** |
| 8-character manual code pairing fallback | **Verified (Live HTTPS)** | **Blocked (Needs macOS Xcode Install)** |
| Expired session (`400`), cancel (`409`), replay (`409`) & brute-force lockout (`409`) | **Verified** | **Relay Enforced** |
| Displaced iOS peer auto-revocation on re-pair (`SEC-P4-01`) | **Verified** | **Relay Enforced** |
| Peer disconnect / revocation detection & token rotation | **Verified** | **Blocked on iPhone Side** |
| Keychain (`AfterFirstUnlockThisDeviceOnly`) relaunch persistence | **Source Audited** | **Blocked (Needs macOS/iPhone)** |
