using Synora.Logging;
using Synora.Models;
using Windows.Storage;
using Windows.System;

namespace Synora.Services;

/// <summary>
/// Abstraction for invoking Windows-supported MSIX / App Installer update installation.
/// </summary>
public interface IUpdatePackageInstaller
{
    Task<UpdateInstallResult> InstallUpdateAsync(
        string verifiedLocalMsixPath,
        GitHubReleaseInfo release,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Hands off a verified MSIX package (or GitHub App Installer manifest) to Windows App Installer
/// for safe in-place updates without ever uninstalling Synora or overwriting running binaries.
/// </summary>
public sealed class WindowsAppInstallerLauncher : IUpdatePackageInstaller
{
    private readonly AppLogger _logger;

    public WindowsAppInstallerLauncher(AppLogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<UpdateInstallResult> InstallUpdateAsync(
        string verifiedLocalMsixPath,
        GitHubReleaseInfo release,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);

        if (cancellationToken.IsCancellationRequested)
        {
            return new UpdateInstallResult(false, false, WasCanceled: true, "Update installation was canceled.");
        }

        try
        {
            // Prefer launching the locally verified MSIX directly via Windows App Installer so the exact
            // SHA-256 + Authenticode-verified package on disk is installed in-place.
            if (!string.IsNullOrWhiteSpace(verifiedLocalMsixPath) && File.Exists(verifiedLocalMsixPath))
            {
                StorageFile file = await StorageFile.GetFileFromPathAsync(verifiedLocalMsixPath);
                bool launchedFile = await Launcher.LaunchFileAsync(file);
                if (launchedFile)
                {
                    _logger.Info("Updates", $"Handed verified package '{Path.GetFileName(verifiedLocalMsixPath)}' to Windows App Installer.");
                    return new UpdateInstallResult(
                        Success: true,
                        RequiresRestart: true,
                        WasCanceled: false,
                        Message: $"Windows App Installer opened for Synora {release.TagName}. Follow the prompt and restart Synora to complete the update.");
                }
            }

            // Secondary path: invoke Windows App Installer via the stable ms-appinstaller protocol URI.
            string manifestUrl = !string.IsNullOrWhiteSpace(release.AppInstallerDownloadUrl)
                ? release.AppInstallerDownloadUrl
                : GitHubReleaseClient.StableAppInstallerUrl;

            if (GitHubReleaseClient.IsTrustedHttpsUrl(manifestUrl))
            {
                var appInstallerUri = new Uri($"ms-appinstaller:?source={Uri.EscapeDataString(manifestUrl)}", UriKind.Absolute);
                bool launchedUri = await Launcher.LaunchUriAsync(appInstallerUri);
                if (launchedUri)
                {
                    _logger.Info("Updates", $"Launched Windows App Installer protocol URI for {release.TagName}.");
                    return new UpdateInstallResult(
                        Success: true,
                        RequiresRestart: true,
                        WasCanceled: false,
                        Message: $"Windows App Installer launched for Synora {release.TagName}. Restart Synora after installation completes.");
                }
            }

            return new UpdateInstallResult(
                Success: false,
                RequiresRestart: false,
                WasCanceled: false,
                Message: "Windows App Installer could not be launched on this system. You can open the GitHub Release page to install manually.");
        }
        catch (OperationCanceledException)
        {
            return new UpdateInstallResult(false, false, WasCanceled: true, "Update installation was canceled.");
        }
        catch (Exception ex)
        {
            _logger.Error("Updates", "Failed to launch Windows App Installer.", ex);
            return new UpdateInstallResult(
                Success: false,
                RequiresRestart: false,
                WasCanceled: false,
                Message: $"Could not launch Windows App Installer ({ex.GetType().Name}).");
        }
    }
}
