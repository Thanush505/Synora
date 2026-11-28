# Synora — Physical iPhone Validation Checklist (`EXT-02C`)

Execute on a physical iPhone (iOS `17.0+`, **Developer Mode** enabled) after installing the signed `Synora` app from Xcode:

- [ ] **Install & Launch:** App installs cleanly with Synora `AppIcon`, launches without crash, and displays `Home`, `Inbox`, `Pair`, and `Settings` tabs.
- [ ] **Notification Permission:** Tap **Allow Notifications** on `HomeView`; verify status changes to `Authorized` and `NotificationManager` transitions to `Registered` with APNs.
- [ ] **Camera Permission:** Open `Pair` → **Scan Windows QR Code**; allow Camera permission and verify live viewfinder loads (test `.denied` recovery link to iOS Settings if desired).
- [ ] **QR Pairing:** Scan the QR code displayed by `Synora` (`0.2.0.0`) on Windows 11; verify both Windows and iPhone show **Paired** with matching device names.
- [ ] **Keychain Persistence:** Force-quit Synora iOS, relaunch, and confirm paired status persists from Keychain (`AfterFirstUnlockThisDeviceOnly`).
- [ ] **Foreground Notification:** Trigger a Windows toast while Synora iOS is open; confirm banner displays and item appears in `InboxView`.
- [ ] **Background Notification:** Background Synora iOS, trigger a Windows toast, confirm lock-screen/banner alert arrives.
- [ ] **Terminated Cold-Launch Tap:** Force-quit Synora iOS, trigger a Windows toast, tap the iOS banner, and confirm Synora launches directly to `Inbox` → `NotificationDetailView`.
- [ ] **Inbox Operations:** Verify deduplication, swipe-delete, **Clear All**, and relaunch persistence.
- [ ] **Unpair & Manual Re-Pair:** Tap **Disconnect & Unpair** in `Settings`, confirm Windows delivery fails (`HTTP 409`), re-pair using the 8-character manual code, and confirm delivery resumes.
