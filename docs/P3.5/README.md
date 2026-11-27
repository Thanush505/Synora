# Synora P3.5 — Pairing & Device Connectivity

## Overview
P3.5 implements the end-to-end pairing and device-connectivity foundation across Windows Synora, `Synora.Relay`, and the `ios/` SwiftUI companion source tree while keeping existing ntfy delivery, notification filtering, retry resilience, and system tray diagnostics intact.

## Windows Components
- **Configuration & DPAPI Storage:**
  - `Synora\Configuration\RelaySettings.cs` & `RelaySettingsStore.cs` (`LocalFolder\config\relay-settings.json`, non-secret metadata only).
  - `Synora\Configuration\RelayCredentialStore.cs` (`LocalFolder\config\relay-token.dpapi`, protected via Windows DPAPI `LOCAL=user`).
- **Relay Target & Service:**
  - `Synora\Services\RelayDeliveryService.cs`: health check, Windows device registration, pairing initiation/polling/cancellation, token rotation, device revocation, and Protocol v1 delivery (`AllowAutoRedirect = false`, zero secret/content logging).
  - `Synora\Services\RelayDeliveryTarget.cs`: implements `INotificationDeliveryTarget` with complete URL/registration/token/pairing validation.
- **QR Generation & UI:**
  - `Synora\Services\QrCodeService.cs` using `QRCoder 1.6.0` (`PngByteQRCode`) to render `synora://pair?...` QR codes without logging tokens.
  - **iPhone Companion & Pairing (Relay)** card in `MainWindow.xaml` / `MainWindow.xaml.cs` / `MainViewModel.cs` with Relay URL test, Pair New iPhone, QR image + 8-char manual code + expiry display, automatic status polling + manual Refresh/Cancel, and Disconnect / Revoke.

## Relay Backend Updates (`relay/src/Synora.Relay`)
- Added `POST /api/v1/pairing/{pairingSessionId}/cancel` (`PairingSessionStatus.Canceled`).
- Added `GET /api/v1/devices/paired` for paired-peer summary.
- Added HTTPS enforcement middleware outside Development (`AllowInsecureHttpForDevelopment`).

## iOS Companion Updates (`ios/`)
- Added `QrScannerView.swift` (`AVFoundation` `AVCaptureSession` QR scanner + `AVCaptureDevice` camera permission & Settings fallback).
- Updated `PairingView.swift`, `SettingsView.swift`, `AppState.swift`, and `RelayAPIClient.swift` for QR + manual 8-char code pairing, loading/error states, Keychain (`kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly`) persistence, and unpairing/revocation.

## Limitations
- **macOS/Xcode unavailable on Windows 11:** iOS Swift/SwiftUI code is source-complete and protocol-aligned but has not been compiled in Xcode or executed on a physical iPhone/Simulator.
- **APNs Push Delivery (Deferred to P3.6):** Real Apple APNs `.p8` push delivery is intentionally out of scope for P3.5 (`MockDownstreamDeliveryProvider` remains active in `Synora.Relay`).
