namespace Synora.Models;

/// <summary>
/// Normalized permission states surfaced to the Synora UI.
/// </summary>
public enum NotificationAccessState
{
    NotRequested,
    AccessGranted,
    AccessDenied,
    AccessUnavailable,
    Error
}

/// <summary>
/// Immutable snapshot describing the outcome of a Windows notification permission check or request.
/// </summary>
public sealed record NotificationAccessSnapshot(
    NotificationAccessState State,
    string RawApiStatus,
    bool HasPackageIdentity,
    string Headline,
    string Explanation,
    string? ErrorMessage,
    DateTimeOffset CheckedAt);
