# Synora P3.6 — Notification Delivery (APNs, Presentation & Inbox)

## Overview
P3.6 completes the end-to-end notification delivery architecture:
Windows Capture -> Windows Filtering/Policy -> `RelayDeliveryTarget` -> `Synora.Relay` -> `ApnsDownstreamDeliveryProvider` (HTTP/2 + ES256 `.p8` JWT) -> Apple APNs -> iOS Presentation (`UNUserNotificationCenterDelegate`) -> Persistent Local `FileInboxStore`.

## APNs Configuration (Relay)
Never commit `.p8` private keys (`*.p8` is excluded in `.gitignore`). Configure via environment variables or user secrets:
- `Relay__DeliveryProvider=APNs`
- `Relay__Apns__Enabled=true`
- `Relay__Apns__UseSandbox=true` (Development) or `false` (Production)
- `Relay__Apns__TeamId=<10-char Apple Team ID>`
- `Relay__Apns__KeyId=<10-char APNs Key ID>`
- `Relay__Apns__BundleId=com.synora.ios`
- `Relay__Apns__PrivateKeyPath=/secure/path/AuthKey_XXXXXXXXXX.p8` (or `Relay__Apns__PrivateKeyPem`)

## Payload Mapping & Size Policy
- `ApnsPayloadMapper` wraps `aps.alert` (`title`, `body`, `sound: "default"`) and `synora` metadata (`v`, `mid`, `nid`, `appId`, `app`, `createdUtc`, `capturedUtc`, `expiresUtc`) and enforces Apple's **4,096-byte** UTF-8 hard limit using Rune-safe binary-search truncation.
- Note: APNs HTTP `200` means **Accepted by APNs** (`DeliveryStateKind.AcceptedByApns`), not guaranteed on-screen display.

## iOS Presentation & Inbox
- `SynoraAppDelegate` + `NotificationManager` handle APNs registration (`didRegisterForRemoteNotificationsWithDeviceToken` -> `POST /api/v1/devices/{id}/apns-token`), foreground banners (`[.banner, .sound, .badge]`), and notification taps.
- `FileInboxStore` persists up to 100 non-expired items in `ApplicationSupport/Synora/inbox.json` with `.completeFileProtectionUntilFirstUserAuthentication`, `messageId`/`notificationId` deduplication, read/unread state, detail view, swipe-delete, and Clear All.

## Manual Validation Checklist (Requires macOS + Xcode + Apple Developer Account + Physical iPhone)
1. Open `ios/` in Xcode on macOS, set Bundle ID & Team, and enable **Push Notifications** + **Background Modes → Remote notifications**.
2. Deploy `Synora.Relay` behind HTTPS with valid `.p8` APNs credentials.
3. Pair Windows Synora with physical iPhone, enable **Forward live notifications to paired iPhone (Relay)**, trigger a Windows toast, and verify APNs acceptance, lock-screen/foreground banner, tap navigation, and `InboxView` persistence.
