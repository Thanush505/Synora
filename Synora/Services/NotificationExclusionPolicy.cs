using Synora.Models;

namespace Synora.Services;

/// <summary>
/// Central policy for excluding notifications from unwanted Windows sources before capture or UI display.
/// </summary>
public static class NotificationExclusionPolicy
{
    public const string PhoneLinkPackageFamilyName = "Microsoft.YourPhone_8wekyb3d8bbwe";
    public const string PhoneLinkAumidPrefix = "Microsoft.YourPhone_8wekyb3d8bbwe!";

    /// <summary>
    /// Returns true when a captured notification originates from an excluded source application.
    /// </summary>
    public static bool IsExcluded(CapturedNotification? notification)
    {
        if (notification is null)
        {
            return false;
        }

        return IsExcludedSource(notification.AppUserModelId, notification.AppDisplayName);
    }

    /// <summary>
    /// Evaluates source metadata using verified Phone Link package/AUMID identity as primary,
    /// falling back to known display names only when no AUMID is provided.
    /// </summary>
    public static bool IsExcludedSource(string? appUserModelId, string? appDisplayName)
    {
        if (!string.IsNullOrWhiteSpace(appUserModelId))
        {
            string trimmedAumid = appUserModelId.Trim();
            return trimmedAumid.StartsWith(PhoneLinkAumidPrefix, StringComparison.OrdinalIgnoreCase)
                || trimmedAumid.Equals(PhoneLinkPackageFamilyName, StringComparison.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(appDisplayName))
        {
            string trimmedName = appDisplayName.Trim();
            return trimmedName.Equals("Phone Link", StringComparison.OrdinalIgnoreCase)
                || trimmedName.Equals("Your Phone", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}
