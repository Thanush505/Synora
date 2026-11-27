using System.Runtime.InteropServices;
using Synora.Configuration;
using Synora.Logging;
using Synora.Models;
using Windows.Foundation.Metadata;
using Windows.System;
using Windows.UI.Notifications.Management;

namespace Synora.Services;

/// <summary>
/// Manages Windows UserNotificationListener availability checks, access status queries, and permission requests.
/// </summary>
public sealed class NotificationPermissionService
{
    private const string ListenerTypeName = "Windows.UI.Notifications.Management.UserNotificationListener";
    private readonly AppLogger _logger;

    public NotificationPermissionService(AppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Queries the current Windows notification listener permission state without prompting the user.
    /// </summary>
    public NotificationAccessSnapshot CheckAccessStatus()
    {
        bool hasIdentity = AppMetadata.HasPackageIdentity();

        if (!TryGetListener(hasIdentity, out UserNotificationListener? listener, out NotificationAccessSnapshot? unavailableSnapshot))
        {
            return unavailableSnapshot!;
        }

        try
        {
            UserNotificationListenerAccessStatus status = listener!.GetAccessStatus();
            NotificationAccessSnapshot snapshot = MapAccessStatus(status, hasIdentity, isPostRequest: false);
            _logger.Info("Permission", $"Checked access status: State={snapshot.State}, RawApiStatus={snapshot.RawApiStatus}.");
            return snapshot;
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Error("Permission", "UnauthorizedAccessException while checking notification access status.", ex);
            return CreateErrorSnapshot(
                hasIdentity,
                "UnauthorizedAccessException",
                "Windows denied permission to query notification listener access. Ensure the MSIX package declares the userNotificationListener capability.",
                ex.Message);
        }
        catch (COMException ex)
        {
            _logger.Error("Permission", "COMException while checking notification access status.", ex);
            return CreateErrorSnapshot(
                hasIdentity,
                $"COMException (0x{ex.HResult:X8})",
                "Windows reported a platform error while checking notification access status.",
                $"{ex.Message} (0x{ex.HResult:X8})");
        }
        catch (Exception ex)
        {
            _logger.Error("Permission", "Unexpected error while checking notification access status.", ex);
            return CreateErrorSnapshot(
                hasIdentity,
                ex.GetType().Name,
                "An unexpected error occurred while checking notification access status.",
                ex.Message);
        }
    }

    /// <summary>
    /// Requests notification listener permission from Windows. Must be invoked on the UI thread.
    /// </summary>
    public async Task<NotificationAccessSnapshot> RequestAccessAsync()
    {
        bool hasIdentity = AppMetadata.HasPackageIdentity();
        _logger.Info("Permission", $"Initiating notification access request (HasPackageIdentity={hasIdentity}).");

        if (!TryGetListener(hasIdentity, out UserNotificationListener? listener, out NotificationAccessSnapshot? unavailableSnapshot))
        {
            return unavailableSnapshot!;
        }

        try
        {
            // RequestAccessAsync must run on the UI thread; preserve the synchronization context.
            UserNotificationListenerAccessStatus status = await listener!.RequestAccessAsync();
            NotificationAccessSnapshot snapshot = MapAccessStatus(status, hasIdentity, isPostRequest: true);
            _logger.Info("Permission", $"Completed access request: State={snapshot.State}, RawApiStatus={snapshot.RawApiStatus}.");
            return snapshot;
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Error("Permission", "UnauthorizedAccessException during RequestAccessAsync.", ex);
            return CreateErrorSnapshot(
                hasIdentity,
                "UnauthorizedAccessException",
                "Windows blocked the permission request. Verify MSIX package identity and the uap3:userNotificationListener manifest capability.",
                ex.Message);
        }
        catch (COMException ex)
        {
            _logger.Error("Permission", "COMException during RequestAccessAsync.", ex);
            return CreateErrorSnapshot(
                hasIdentity,
                $"COMException (0x{ex.HResult:X8})",
                "Windows could not complete the notification permission prompt.",
                $"{ex.Message} (0x{ex.HResult:X8})");
        }
        catch (Exception ex)
        {
            _logger.Error("Permission", "Unexpected error during RequestAccessAsync.", ex);
            return CreateErrorSnapshot(
                hasIdentity,
                ex.GetType().Name,
                "An unexpected error occurred while requesting notification access.",
                ex.Message);
        }
    }

    /// <summary>
    /// Opens the Windows Settings page where users can manually manage notification access permissions.
    /// </summary>
    public async Task<bool> OpenNotificationSettingsAsync()
    {
        try
        {
            _logger.Info("Permission", $"Launching Windows Settings URI: {AppMetadata.NotificationPrivacySettingsUri}");
            bool launched = await Launcher.LaunchUriAsync(new Uri(AppMetadata.NotificationPrivacySettingsUri));
            _logger.Info("Permission", $"Settings launch result: {launched}");
            return launched;
        }
        catch (Exception ex)
        {
            _logger.Error("Permission", "Failed to open Windows notification privacy settings.", ex);
            return false;
        }
    }

    private bool TryGetListener(
        bool hasIdentity,
        out UserNotificationListener? listener,
        out NotificationAccessSnapshot? unavailableSnapshot)
    {
        listener = null;
        unavailableSnapshot = null;

        if (!hasIdentity)
        {
            _logger.Warning("Permission", "Process does not have MSIX package identity; UserNotificationListener requires a packaged app.");
            unavailableSnapshot = new NotificationAccessSnapshot(
                NotificationAccessState.AccessUnavailable,
                "NoPackageIdentity",
                HasPackageIdentity: false,
                Headline: "Notification access unavailable (unpackaged)",
                Explanation: "Windows requires MSIX package identity and the userNotificationListener capability to use UserNotificationListener. Launch Synora as an installed MSIX package to check or request notification access.",
                ErrorMessage: null,
                CheckedAt: DateTimeOffset.Now);
            return false;
        }

        if (!ApiInformation.IsTypePresent(ListenerTypeName))
        {
            _logger.Warning("Permission", "UserNotificationListener WinRT type is not present on this OS environment.");
            unavailableSnapshot = new NotificationAccessSnapshot(
                NotificationAccessState.AccessUnavailable,
                "ApiNotPresent",
                HasPackageIdentity: true,
                Headline: "Notification listener API unavailable",
                Explanation: "The Windows UserNotificationListener API is not available on this Windows configuration.",
                ErrorMessage: null,
                CheckedAt: DateTimeOffset.Now);
            return false;
        }

        try
        {
            listener = UserNotificationListener.Current;
            if (listener is null)
            {
                _logger.Warning("Permission", "UserNotificationListener.Current returned null.");
                unavailableSnapshot = new NotificationAccessSnapshot(
                    NotificationAccessState.AccessUnavailable,
                    "ListenerNull",
                    HasPackageIdentity: true,
                    Headline: "Notification listener unavailable",
                    Explanation: "Windows did not return a UserNotificationListener instance for the current user session.",
                    ErrorMessage: null,
                    CheckedAt: DateTimeOffset.Now);
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Permission", "Failed to acquire UserNotificationListener.Current.", ex);
            unavailableSnapshot = CreateErrorSnapshot(
                hasIdentity,
                ex.GetType().Name,
                "Unable to obtain the Windows UserNotificationListener instance.",
                ex.Message);
            return false;
        }
    }

    private static NotificationAccessSnapshot MapAccessStatus(
        UserNotificationListenerAccessStatus status,
        bool hasIdentity,
        bool isPostRequest)
    {
        DateTimeOffset now = DateTimeOffset.Now;
        string raw = status.ToString();

        return status switch
        {
            UserNotificationListenerAccessStatus.Allowed => new NotificationAccessSnapshot(
                NotificationAccessState.AccessGranted,
                raw,
                hasIdentity,
                Headline: "Notification access granted",
                Explanation: "Synora is authorized by Windows to access notifications via UserNotificationListener. Notification capture will be implemented in the next milestone.",
                ErrorMessage: null,
                CheckedAt: now),

            UserNotificationListenerAccessStatus.Denied => new NotificationAccessSnapshot(
                NotificationAccessState.AccessDenied,
                raw,
                hasIdentity,
                Headline: "Notification access denied",
                Explanation: "Windows has blocked notification access for Synora. Windows does not re-show the consent prompt after a denial; open Windows Settings > Privacy & security > Notifications to enable access, then click Refresh Status.",
                ErrorMessage: null,
                CheckedAt: now),

            UserNotificationListenerAccessStatus.Unspecified => new NotificationAccessSnapshot(
                NotificationAccessState.NotRequested,
                raw,
                hasIdentity,
                Headline: isPostRequest
                    ? "Permission prompt dismissed or still unspecified"
                    : "Notification access not yet requested",
                Explanation: "Granting notification access allows Synora to listen for incoming Windows notifications locally so future milestones can forward them. Click Grant Notification Access to open the Windows consent prompt.",
                ErrorMessage: null,
                CheckedAt: now),

            _ => new NotificationAccessSnapshot(
                NotificationAccessState.Error,
                $"Unexpected({raw})",
                hasIdentity,
                Headline: "Unexpected permission state",
                Explanation: $"Windows returned an unrecognized UserNotificationListenerAccessStatus value: '{raw}'.",
                ErrorMessage: $"Unrecognized status value: {raw}",
                CheckedAt: now)
        };
    }

    private static NotificationAccessSnapshot CreateErrorSnapshot(
        bool hasIdentity,
        string rawStatus,
        string explanation,
        string errorMessage)
    {
        return new NotificationAccessSnapshot(
            NotificationAccessState.Error,
            rawStatus,
            hasIdentity,
            Headline: "Unable to verify notification access",
            Explanation: explanation,
            ErrorMessage: errorMessage,
            CheckedAt: DateTimeOffset.Now);
    }
}
