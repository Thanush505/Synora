namespace Synora.Models;

/// <summary>
/// Operational states of the Synora Windows notification capture engine.
/// </summary>
public enum CaptureEngineState
{
    Stopped,
    Starting,
    Running,
    PermissionRequired,
    Error
}

/// <summary>
/// Immutable status update emitted by the notification capture service.
/// </summary>
public sealed record CaptureStatusSnapshot(
    CaptureEngineState State,
    string StatusMessage,
    string? ErrorMessage);
