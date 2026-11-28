# Synora — Apple Signing & APNs Setup Guide (`EXT-02`)

> **Security Rules:** Never commit `.p8` keys, `.p12`/`.cer` certificates, or `.env` files. Never embed APNs private keys in the iOS app. Store `.p8` files outside Git with `chmod 600`/`640`.

## 1. Apple Developer Portal Configuration
1. **Team ID:** Copy your **10-character Team ID** from **Membership details**.
2. **App ID & Bundle ID:** Under **Identifiers → + → App IDs → App**, register an explicit Bundle ID (e.g., `com.<yourorg>.synora.ios`) and check **Push Notifications**.
3. **APNs Auth Key (`.p8`):** Under **Keys → +**, enable **Apple Push Notifications service (APNs)**, register, download `AuthKey_<KEYID>.p8` (one-time download), and record the **10-character Key ID**.
4. **Device Registration:** Connect your physical iPhone to Xcode (Automatic Signing registers its UDID and manages Development provisioning automatically).

## 2. Sandbox vs Production & Signing Matrix

| Build Type | Xcode Signing | iOS Entitlement File | `aps-environment` | APNs Endpoint | Relay `UseSandbox` |
|---|---|---|---|---|---|
| **Xcode Debug (`Cmd+R` to iPhone)** | Apple Development + Dev Profile | `ios/Synora/Synora.entitlements` | `development` | `api.sandbox.push.apple.com` | `true` (`apnsEnvironment: "sandbox"`) |
| **Release / Archive / TestFlight** | Apple Distribution + Dist Profile | `ios/Synora/SynoraRelease.entitlements` | `production` | `api.push.apple.com` | `false` (`apnsEnvironment: "production"`) |

## 3. Safe Relay Credential Injection (`/etc/synora-relay/synora-relay.env`)
Set `Relay__DeliveryProvider=APNs`, `Relay__Apns__Enabled=true`, `Relay__Apns__TeamId`, `Relay__Apns__KeyId`, `Relay__Apns__BundleId`, `Relay__Apns__UseSandbox`, and `Relay__Apns__PrivateKeyPath=/etc/synora-relay/AuthKey_<KEYID>.p8`, then verify `GET https://relay.<yourdomain>/health` reports `"apnsConfigured": true` and the matching `"apnsEnvironment"`.
