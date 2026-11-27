using Synora.Models;

namespace Synora.Configuration;

/// <summary>
/// Non-secret persisted configuration controlling how Synora starts and initializes.
/// Never stores credentials or sensitive data.
/// </summary>
public sealed record LaunchBehaviorSettings(
    bool StartWithWindows = false,
    bool StartMinimizedToTray = false,
    bool AutoStartCapture = false)
{
    public static LaunchBehaviorSettings Default => new(
        StartWithWindows: false,
        StartMinimizedToTray: false,
        AutoStartCapture: false);
}

/// <summary>
/// Pure decision policy for startup window visibility and automatic notification capture.
/// </summary>
public static class LaunchBehaviorPolicy
{
    /// <summary>
    /// Determines whether Synora should keep the main window hidden on launch.
    /// Falls back to showing the main window if system tray initialization failed so the user is never stranded.
    /// </summary>
    public static bool ShouldLaunchHiddenToTray(LaunchBehaviorSettings settings, bool isTrayInitialized)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.StartMinimizedToTray && isTrayInitialized;
    }

    /// <summary>
    /// Determines whether notification capture should be started automatically during launch initialization.
    /// Prevents duplicate start attempts if capture is already starting or running.
    /// </summary>
    public static bool ShouldAutoStartCapture(LaunchBehaviorSettings settings, CaptureEngineState currentState)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.AutoStartCapture
            && currentState is not (CaptureEngineState.Starting or CaptureEngineState.Running);
    }
}
