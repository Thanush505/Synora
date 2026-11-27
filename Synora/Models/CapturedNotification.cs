namespace Synora.Models;

/// <summary>
/// Indicates whether a notification was retrieved during initial snapshot load or via a live listener event.
/// </summary>
public enum NotificationCaptureOrigin
{
    InitialRetrieval,
    LiveEvent
}

/// <summary>
/// Normalized, UI-independent representation of a captured Windows notification ready for UI display or future delivery.
/// </summary>
public sealed record CapturedNotification(
    uint NotificationId,
    string NormalizedId,
    string DeduplicationKey,
    string? AppUserModelId,
    string? AppDisplayName,
    string? Title,
    string? Body,
    DateTimeOffset? NotificationTimestampUtc,
    DateTimeOffset CapturedAtUtc,
    NotificationCaptureOrigin Origin)
{
    public DateTimeOffset EffectiveTimestampUtc => NotificationTimestampUtc ?? CapturedAtUtc;

    public bool HasContent => !string.IsNullOrWhiteSpace(Title) || !string.IsNullOrWhiteSpace(Body);

    public string DisplaySource =>
        !string.IsNullOrWhiteSpace(AppDisplayName) ? AppDisplayName :
        !string.IsNullOrWhiteSpace(AppUserModelId) ? AppUserModelId :
        "Unknown application";

    public string DisplayTitle =>
        !string.IsNullOrWhiteSpace(Title) ? Title : "(No title)";

    public string DisplayBody =>
        !string.IsNullOrWhiteSpace(Body) ? Body : "(No message content)";

    public string DisplayTimestamp =>
        EffectiveTimestampUtc.ToLocalTime().ToString("HH:mm:ss");

    public string OriginLabel =>
        Origin == NotificationCaptureOrigin.InitialRetrieval ? "Existing" : "Live";
}
