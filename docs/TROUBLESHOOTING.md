# Synora Troubleshooting Guide (`v0.2.0`)

| Issue | Likely Cause | Resolution |
|---|---|---|
| **Notification Access Denied / Unavailable** | Windows permission not granted or running unpackaged | Launch via MSIX package; click **Open Windows Settings** and enable Notifications for Synora. |
| **Relay Unreachable** | Relay service stopped, wrong URL, or firewall | Verify `GET <relay-url>/health`; ensure `https://` in production (loopback `http://127.0.0.1` only in dev). |
| **HTTPS / Upgrade Required (`426`)** | Plaintext HTTP used against non-dev Relay | Configure Caddy/Nginx TLS reverse proxy and use `https://`. |
| **Pairing Expired / Locked Out** | 5-minute TTL elapsed or 5 failed attempts | Click **Cancel Pairing** → **Pair New iPhone** on Windows to start a fresh session. |
| **QR Scanner Permission Denied (iOS)** | Camera permission denied | Tap **Open iOS Settings** in `QrScannerView` and allow Camera, or use **Manual 8-Character Code**. |
| **HTTP `401` / Revoked Device** | Device revoked or token rotated | On Windows, click **Reset Relay Config** and re-pair; on iOS, tap **Disconnect & Unpair** and re-pair. |
| **APNs `BadDeviceToken` / `Unregistered`** | Sandbox vs Production mismatch or old iOS token | Ensure `Relay__Apns__UseSandbox` matches Xcode build (`true` for dev, `false` for TestFlight/App Store). |
| **Tray Icon Missing** | Explorer restarted or tray init failed | Synora handles `TaskbarCreated` automatically; if tray init failed, closing `X` exits cleanly so Synora isn't stranded. |
