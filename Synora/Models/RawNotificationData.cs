namespace Synora.Models;

/// <summary>
/// Raw, unvalidated payload extracted from a Windows UserNotification before normalization and filtering.
/// </summary>
public sealed record RawNotificationData(
    uint NotificationId,
    string? AppUserModelId,
    string? AppDisplayName,
    IReadOnlyList<string?>? TextElements,
    DateTimeOffset? RawCreationTime,
    DateTimeOffset CapturedAtUtc,
    NotificationCaptureOrigin Origin);
