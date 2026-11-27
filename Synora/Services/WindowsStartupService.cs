using Synora.Configuration;
using Synora.Logging;
using Windows.ApplicationModel;

namespace Synora.Services;

/// <summary>
/// Normalized representation of Windows MSIX StartupTask status.
/// </summary>
public enum WindowsStartupStatus
{
    Disabled = 0,
    Enabled = 1,
    EnabledByPolicy = 2,
    DisabledByUser = 3,
    DisabledByPolicy = 4,
    Unavailable = 5,
    Error = 6
}

/// <summary>
/// Snapshot of the actual Windows startup task state and user-facing guidance.
/// </summary>
public sealed record WindowsStartupSnapshot(
    WindowsStartupStatus Status,
    bool IsEnabled,
    bool CanToggle,
    string BadgeText,
    string Message,
    string? FeedbackMessage = null,
    bool IsFeedbackError = false);

/// <summary>
/// Manages Windows startup registration using the supported MSIX StartupTask API
/// (Windows.ApplicationModel.StartupTask) without registry edits or scheduled tasks.
/// </summary>
public sealed class WindowsStartupService
{
    public const string StartupTaskId = "SynoraStartupTask";

    private readonly AppLogger _logger;

    public WindowsStartupService(AppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<WindowsStartupSnapshot> GetStatusAsync()
    {
        if (!AppMetadata.HasPackageIdentity())
        {
            _logger.Warning("StartupTask", "StartupTask API unavailable because app is running without MSIX package identity.");
            return CreateUnavailableSnapshot("Windows startup requires running Synora as an installed MSIX package.");
        }

        try
        {
            StartupTask startupTask = await StartupTask.GetAsync(StartupTaskId);
            WindowsStartupSnapshot snapshot = MapState(startupTask.State);
            _logger.Info("StartupTask", $"Queried Windows StartupTask '{StartupTaskId}': State={startupTask.State}, IsEnabled={snapshot.IsEnabled}.");
            return snapshot;
        }
        catch (Exception ex)
        {
            _logger.Error("StartupTask", $"Failed to query Windows StartupTask '{StartupTaskId}'.", ex);
            return new WindowsStartupSnapshot(
                Status: WindowsStartupStatus.Error,
                IsEnabled: false,
                CanToggle: false,
                BadgeText: "Unavailable",
                Message: "Could not read Windows startup status from the operating system.",
                FeedbackMessage: "Windows startup status could not be checked right now.",
                IsFeedbackError: true);
        }
    }

    public async Task<WindowsStartupSnapshot> SetEnabledAsync(bool enable)
    {
        if (!AppMetadata.HasPackageIdentity())
        {
            _logger.Warning("StartupTask", "Cannot change Windows startup state without MSIX package identity.");
            return CreateUnavailableSnapshot("Windows startup can only be configured when running the packaged MSIX app.");
        }

        try
        {
            StartupTask startupTask = await StartupTask.GetAsync(StartupTaskId);

            if (enable)
            {
                StartupTaskState resultState = await startupTask.RequestEnableAsync();
                _logger.Info("StartupTask", $"Requested StartupTask enable for '{StartupTaskId}': ResultingState={resultState}.");

                WindowsStartupSnapshot snapshot = MapState(resultState);
                if (resultState == StartupTaskState.DisabledByUser)
                {
                    return snapshot with
                    {
                        FeedbackMessage = "Windows startup is disabled in Windows Settings or Task Manager. Re-enable Synora in Settings > Apps > Startup.",
                        IsFeedbackError = true
                    };
                }

                if (resultState == StartupTaskState.DisabledByPolicy)
                {
                    return snapshot with
                    {
                        FeedbackMessage = "Windows startup for Synora is blocked by system or organization policy.",
                        IsFeedbackError = true
                    };
                }

                if (resultState == StartupTaskState.Disabled)
                {
                    return snapshot with
                    {
                        FeedbackMessage = "Windows did not enable startup for Synora. Check Settings > Apps > Startup.",
                        IsFeedbackError = true
                    };
                }

                return snapshot with
                {
                    FeedbackMessage = "Synora is now configured to start automatically with Windows.",
                    IsFeedbackError = false
                };
            }
            else
            {
                if (startupTask.State == StartupTaskState.EnabledByPolicy)
                {
                    _logger.Warning("StartupTask", $"StartupTask '{StartupTaskId}' is EnabledByPolicy and cannot be disabled by the app.");
                    return MapState(startupTask.State) with
                    {
                        FeedbackMessage = "Windows startup is enforced by system policy and cannot be disabled here.",
                        IsFeedbackError = true
                    };
                }

                startupTask.Disable();
                StartupTask refreshed = await StartupTask.GetAsync(StartupTaskId);
                _logger.Info("StartupTask", $"Disabled StartupTask '{StartupTaskId}': ResultingState={refreshed.State}.");

                return MapState(refreshed.State) with
                {
                    FeedbackMessage = "Synora will no longer start automatically with Windows.",
                    IsFeedbackError = false
                };
            }
        }
        catch (Exception ex)
        {
            _logger.Error("StartupTask", $"Failed to change Windows StartupTask '{StartupTaskId}' (enable={enable}).", ex);
            return new WindowsStartupSnapshot(
                Status: WindowsStartupStatus.Error,
                IsEnabled: false,
                CanToggle: true,
                BadgeText: "Error",
                Message: "Windows reported an error while updating startup registration.",
                FeedbackMessage: "Could not update Windows startup setting. Try again or check Settings > Apps > Startup.",
                IsFeedbackError: true);
        }
    }

    public static WindowsStartupSnapshot MapState(StartupTaskState state) => state switch
    {
        StartupTaskState.Enabled => new WindowsStartupSnapshot(
            Status: WindowsStartupStatus.Enabled,
            IsEnabled: true,
            CanToggle: true,
            BadgeText: "Enabled",
            Message: "Synora is enabled to start automatically when you sign in to Windows."),

        StartupTaskState.EnabledByPolicy => new WindowsStartupSnapshot(
            Status: WindowsStartupStatus.EnabledByPolicy,
            IsEnabled: true,
            CanToggle: false,
            BadgeText: "Enabled by Policy",
            Message: "Windows startup is enabled by system or organization policy."),

        StartupTaskState.Disabled => new WindowsStartupSnapshot(
            Status: WindowsStartupStatus.Disabled,
            IsEnabled: false,
            CanToggle: true,
            BadgeText: "Disabled",
            Message: "Synora does not start automatically when Windows starts."),

        StartupTaskState.DisabledByUser => new WindowsStartupSnapshot(
            Status: WindowsStartupStatus.DisabledByUser,
            IsEnabled: false,
            CanToggle: true,
            BadgeText: "Disabled in Windows",
            Message: "Startup was disabled in Windows Settings or Task Manager. Re-enable Synora under Settings > Apps > Startup."),

        StartupTaskState.DisabledByPolicy => new WindowsStartupSnapshot(
            Status: WindowsStartupStatus.DisabledByPolicy,
            IsEnabled: false,
            CanToggle: false,
            BadgeText: "Blocked by Policy",
            Message: "Windows startup for Synora is disabled by system or organization policy."),

        _ => CreateUnavailableSnapshot("Windows startup status could not be determined.")
    };

    private static WindowsStartupSnapshot CreateUnavailableSnapshot(string message) => new(
        Status: WindowsStartupStatus.Unavailable,
        IsEnabled: false,
        CanToggle: false,
        BadgeText: "Unavailable",
        Message: message);
}
