namespace Synora.Configuration;

/// <summary>
/// Non-secret persisted configuration controlling Synora's GitHub-based update behavior.
/// </summary>
public sealed record UpdateSettings(
    bool AutoCheckForUpdates = true,
    bool AutoDownloadUpdates = true,
    bool AutoInstallUpdates = false,
    bool IncludePrereleases = false,
    DateTimeOffset? LastCheckedUtc = null,
    string? PostponedVersion = null)
{
    public static UpdateSettings Default => new(
        AutoCheckForUpdates: true,
        AutoDownloadUpdates: true,
        AutoInstallUpdates: false,
        IncludePrereleases: false,
        LastCheckedUtc: null,
        PostponedVersion: null);
}
