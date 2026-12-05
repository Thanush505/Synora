namespace Synora.Models;

/// <summary>
/// Operational state of Synora's GitHub-based update manager.
/// </summary>
public enum UpdateState
{
    Idle = 0,
    Checking = 1,
    UpToDate = 2,
    UpdateAvailable = 3,
    Downloading = 4,
    ReadyToInstall = 5,
    Installing = 6,
    InstallPendingRestart = 7,
    Error = 8
}

/// <summary>
/// Validated release metadata retrieved from GitHub Releases.
/// </summary>
public sealed record GitHubReleaseInfo(
    string TagName,
    Version Version,
    string Name,
    string ReleaseNotes,
    DateTimeOffset? PublishedAtUtc,
    string HtmlUrl,
    bool IsPrerelease,
    bool IsMandatory,
    string MsixAssetName,
    string MsixDownloadUrl,
    long MsixAssetSizeBytes,
    string? ChecksumsDownloadUrl,
    string? AppInstallerDownloadUrl);

/// <summary>
/// Result of querying GitHub Releases for a newer Synora package.
/// </summary>
public sealed record UpdateCheckResult(
    bool Success,
    bool IsUpdateAvailable,
    GitHubReleaseInfo? Release,
    string Message,
    bool IsRateLimited = false,
    bool IsOfflineOrNetworkError = false);

/// <summary>
/// Result of validating a downloaded MSIX update package (filename, checksum, manifest identity, and signature).
/// </summary>
public sealed record UpdatePackageValidationResult(
    bool IsValid,
    string Message,
    string? ActualSha256 = null,
    string? ManifestPackageName = null,
    string? ManifestPublisher = null,
    string? ManifestVersion = null,
    string? ManifestArchitecture = null,
    string? SignerSubject = null);

/// <summary>
/// Result of downloading and verifying an MSIX update package.
/// </summary>
public sealed record UpdateDownloadResult(
    bool Success,
    string? LocalPackagePath,
    UpdatePackageValidationResult? Validation,
    string Message,
    bool IsCanceled = false);

/// <summary>
/// Result of invoking Windows App Installer / MSIX update installation.
/// </summary>
public sealed record UpdateInstallResult(
    bool Success,
    bool RequiresRestart,
    bool WasCanceled,
    string Message);

/// <summary>
/// Snapshot of update state surfaced to MainViewModel, SettingsPage, and MainWindow banner.
/// </summary>
public sealed record UpdateStatusSnapshot(
    UpdateState State,
    string CurrentVersion,
    string? LatestVersion,
    string StatusBadgeText,
    string StatusMessage,
    string? ErrorMessage,
    DateTimeOffset? LastCheckedUtc,
    GitHubReleaseInfo? AvailableRelease,
    double DownloadProgressPercent,
    string? DownloadedPackagePath,
    bool ShowInAppBanner);
