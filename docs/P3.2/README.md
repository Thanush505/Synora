# Synora P3.2 — Windows Delivery Abstraction & Protocol v1

- **Delivery Abstraction (`Synora\Services\INotificationDeliveryTarget.cs`):** Defines `INotificationDeliveryTarget`, `DeliveryTargetResult`, `DeliveryConfigurationValidation`, and `NtfyDeliveryTargetAdapter` (wrapping `NtfyDeliveryService` without altering existing ntfy retry, auth, filtering, or Phone Link exclusion).
- **Protocol v1 (`Synora\Protocol\NotificationProtocolV1.cs`):** Versioned UTF-8 JSON (`protocolVersion: "1"`) with `messageId`, `notificationId`, `source`, `content`, `timestamps` (UTC ISO-8601), and `delivery`.
- **Byte-Aware Payload Sizing (`NotificationPayloadSizePolicy`):** Default `3,584`-byte UTF-8 budget (below APNs's `4,096`-byte hard limit). Uses Unicode `Rune` binary search truncation on `Body` first (then `Title`) while preserving all protocol metadata and rejecting budgets too small for fixed overhead.
- **Pairing Payload (`Synora\Protocol\PairingPayloadV1.cs`):** Generates 256-bit cryptographically random single-use pairing tokens (`RandomNumberGenerator.GetBytes(32)`), 5-minute default TTL, optional 8-character manual lookup code, HTTPS enforcement (loopback HTTP allowed only via explicit dev flag), and `synora://pair?...` QR URI + JSON serialization.
- **Tests:** 7 new unit tests in `Synora.Tests\Protocol\DeliveryAbstractionAndProtocolTests.cs` (total Windows suite: **95 passing**).
