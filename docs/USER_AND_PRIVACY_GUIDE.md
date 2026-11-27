# Synora User, Privacy & Data Retention Guide (`v0.2.0`)

## Privacy Guarantees
- **No Analytics / No Telemetry:** Synora collects zero usage telemetry.
- **Privacy-Safe Logs:** Windows and Relay logs record only normalized notification IDs (`win:15734`), attempt counts, HTTP status codes, and error categories — **never** notification titles, bodies, topics, Bearer tokens, pairing tokens, or APNs device tokens.
- **Phone Link Excluded:** Notifications from Windows Phone Link (`Microsoft.YourPhone_8wekyb3d8bbwe!`) are always excluded before capture/display/forwarding.
- **Live-Only Forwarding:** Existing Action Center history captured on startup (`InitialRetrieval`) is never forwarded.

## Data Retention & Removal
- **Windows Settings (`LocalFolder\config\*.json`):** Stores ntfy URL/topic, Relay URL/paired IDs, launch preferences, and discovered app AUMIDs (never titles/bodies). Reset via **Reset Relay Config** or uninstall.
- **Windows Credentials (`ntfy-token.dpapi`, `relay-token.dpapi`):** User-scoped Windows DPAPI (`LOCAL=user`). Remove via **Remove Token**, **Disconnect / Revoke**, or **Reset Relay Config**.
- **Relay State (`relay-state.json`):** Stores device IDs, SHA-256 token hashes, hashed pairing sessions (pruned after 24h), and up to 5,000 metadata-only `DeliveryAuditRecord`s (zero titles/bodies).
- **iOS Keychain & Inbox:** Credentials stored with `kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly`; up to 100 non-expired alerts stored locally in `ApplicationSupport/Synora/inbox.json` (`completeFileProtectionUntilFirstUserAuthentication`). Clear anytime via **Clear All** or **Disconnect & Unpair**.
