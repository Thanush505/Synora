using System.Text.Json.Serialization;

namespace Synora.Relay.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RelayDeviceType
{
    Windows = 0,
    Ios = 1
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RelayDeviceStatus
{
    Active = 0,
    Revoked = 1
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PairingSessionStatus
{
    Pending = 0,
    Completed = 1,
    Expired = 2,
    LockedOut = 3,
    Canceled = 4
}

public sealed record RegisteredDeviceRecord(
    string DeviceId,
    string DeviceName,
    RelayDeviceType DeviceType,
    RelayDeviceStatus Status,
    string TokenHash,
    string TokenScope,
    DateTimeOffset CreatedUtc,
    DateTimeOffset LastActivityUtc,
    string? PairedWithDeviceId = null,
    string? ApnsDeviceToken = null);

public sealed record PairingSessionRecord(
    string PairingSessionId,
    string WindowsDeviceId,
    string PairingTokenHash,
    string ManualCodeHash,
    DateTimeOffset CreatedUtc,
    DateTimeOffset ExpiresUtc,
    PairingSessionStatus Status,
    int FailedAttempts,
    string? CompletedIosDeviceId = null);

public sealed record DeliveryAuditRecord(
    string MessageId,
    string NotificationId,
    string SourceDeviceId,
    string TargetDeviceId,
    string Outcome,
    DateTimeOffset RecordedUtc,
    DateTimeOffset ExpiresUtc,
    string DeliveryState = "Accepted",
    string ErrorCategory = "None");

public sealed record UpdateApnsTokenRequest(
    string? ApnsDeviceToken);

// --- HTTP API DTOs ---

public sealed record RegisterDeviceRequest(
    string? DeviceName,
    RelayDeviceType DeviceType,
    string? ApnsDeviceToken = null);

public sealed record RegisterDeviceResponse(
    string DeviceId,
    string DeviceName,
    RelayDeviceType DeviceType,
    string AccessToken,
    string Scope,
    DateTimeOffset CreatedUtc);

public sealed record InitiatePairingRequest(
    int? TtlSeconds = null);

public sealed record InitiatePairingResponse(
    string PairingSessionId,
    string PairingToken,
    string ManualCode,
    DateTimeOffset ExpiresUtc);

public sealed record CompletePairingRequest(
    string? PairingSessionId,
    string? PairingToken,
    string? ManualCode,
    string? IosDeviceName,
    string? ApnsDeviceToken = null);

public sealed record CompletePairingResponse(
    string PairingSessionId,
    string IosDeviceId,
    string IosDeviceName,
    string PairedWindowsDeviceId,
    string PairedWindowsDeviceName,
    string AccessToken,
    string Scope);

public sealed record PairingStatusResponse(
    string PairingSessionId,
    PairingSessionStatus Status,
    DateTimeOffset ExpiresUtc,
    string? PairedIosDeviceId,
    string? PairedIosDeviceName);

public sealed record RotateTokenResponse(
    string DeviceId,
    string AccessToken,
    string Scope,
    DateTimeOffset RotatedUtc);

public sealed record PairedDeviceSummaryResponse(
    bool IsPaired,
    string? PairedDeviceId,
    string? PairedDeviceName,
    RelayDeviceStatus? PairedDeviceStatus,
    DateTimeOffset? PairedDeviceCreatedUtc,
    DateTimeOffset? PairedDeviceLastActivityUtc);

public sealed record NotificationSourceDto(
    [property: JsonPropertyName("appId")] string? AppId,
    [property: JsonPropertyName("displayName")] string? DisplayName);

public sealed record NotificationContentDto(
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("body")] string? Body);

public sealed record NotificationTimestampsDto(
    [property: JsonPropertyName("createdUtc")] DateTimeOffset CreatedUtc,
    [property: JsonPropertyName("capturedUtc")] DateTimeOffset CapturedUtc,
    [property: JsonPropertyName("expiresUtc")] DateTimeOffset ExpiresUtc);

public sealed record NotificationDeliveryDto(
    [property: JsonPropertyName("origin")] string? Origin,
    [property: JsonPropertyName("sourceDeviceId")] string? SourceDeviceId);

public sealed record NotificationProtocolV1Dto(
    [property: JsonPropertyName("protocolVersion")] string? ProtocolVersion,
    [property: JsonPropertyName("messageId")] string? MessageId,
    [property: JsonPropertyName("notificationId")] string? NotificationId,
    [property: JsonPropertyName("source")] NotificationSourceDto? Source,
    [property: JsonPropertyName("content")] NotificationContentDto? Content,
    [property: JsonPropertyName("timestamps")] NotificationTimestampsDto? Timestamps,
    [property: JsonPropertyName("delivery")] NotificationDeliveryDto? Delivery);

public sealed record NotificationIngestResponse(
    string MessageId,
    string Status,
    bool IsDuplicate,
    string DeliveryProvider);
