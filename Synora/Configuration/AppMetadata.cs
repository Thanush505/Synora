using System.Reflection;
using System.Runtime.InteropServices;
using Windows.ApplicationModel;

namespace Synora.Configuration;

/// <summary>
/// Application identity, version, and Windows package environment metadata.
/// </summary>
public static class AppMetadata
{
    public const string AppName = "Synora";
    public const string ReleaseVersion = "0.2.2";
    public const string Tagline = "Seamlessly connected. Never miss a notification.";
    public const string NotificationPrivacySettingsUri = "ms-settings:privacy-notifications";

    /// <summary>
    /// Returns true if the current process is running with an MSIX package identity.
    /// </summary>
    public static bool HasPackageIdentity()
    {
        try
        {
            _ = Package.Current.Id;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (COMException)
        {
            return false;
        }
    }

    /// <summary>
    /// Gets the package version when packaged, or assembly version when unpackaged.
    /// </summary>
    public static string GetDisplayVersion()
    {
        if (HasPackageIdentity())
        {
            PackageVersion v = Package.Current.Id.Version;
            return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
        }

        Version? asmVersion = Assembly.GetExecutingAssembly().GetName().Version;
        return asmVersion is not null
            ? $"{asmVersion.Major}.{asmVersion.Minor}.{asmVersion.Build}"
            : ReleaseVersion;
    }

    /// <summary>
    /// Gets a human-readable package identity summary for diagnostics and display.
    /// </summary>
    public static string GetPackageFamilyName()
    {
        if (!HasPackageIdentity())
        {
            return "Unpackaged (no MSIX identity)";
        }

        return Package.Current.Id.FamilyName;
    }
}
