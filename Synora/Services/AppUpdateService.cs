using System.Net.Http.Headers;
using Synora.Configuration;
using Synora.Logging;
using Synora.Models;
using Windows.Storage;

namespace Synora.Services;

/// <summary>
/// Central update manager coordinating GitHub release discovery, user preferences,
/// verified HTTPS MSIX downloads, Windows App Installer handoff, and in-app update notifications.
/// </summary>
public sealed class AppUpdateService : IDisposable
{
    private readonly UpdateSettingsStore _settingsStore;
    private readonly IGitHubReleaseClient _releaseClient;
    private readonly UpdatePackageVerifier _packageVerifier;
    private readonly IUpdatePackageInstaller _installer;
    private readonly AppLogger _logger;
    private readonly HttpClient _downloadClient;
    private readonly string _downloadDirectory;
    private readonly Func<string> _currentVersionProvider;
    private readonly Lock _syncLock = new();

    private UpdateSettings _settings;
    private UpdateState _state = UpdateState.Idle;
    private string _statusBadgeText = "Not Checked";
    private string _statusMessage = "Check for updates to see if a newer version of Synora is available.";
    private string? _errorMessage;
    private GitHubReleaseInfo? _availableRelease;
    private double _downloadProgressPercent;
    private string? _downloadedPackagePath;
    private bool _bannerDismissedForSession;
    private bool _isDisposed;

    public AppUpdateService(
        UpdateSettingsStore settingsStore,
        IGitHubReleaseClient releaseClient,
        UpdatePackageVerifier packageVerifier,
        IUpdatePackageInstaller installer,
        AppLogger logger,
        HttpMessageHandler? downloadHttpHandler = null,
        string? downloadDirectory = null,
        Func<string>? currentVersionProvider = null)
    {
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _releaseClient = releaseClient ?? throw new ArgumentNullException(nameof(releaseClient));
        _packageVerifier = packageVerifier ?? throw new ArgumentNullException(nameof(packageVerifier));
        _installer = installer ?? throw new ArgumentNullException(nameof(installer));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _downloadDirectory = string.IsNullOrWhiteSpace(downloadDirectory)
            ? ResolveDefaultDownloadDirectory()
            : downloadDirectory;
        _currentVersionProvider = currentVersionProvider ?? AppMetadata.GetDisplayVersion;

        HttpMessageHandler handler = downloadHttpHandler ?? new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            AllowAutoRedirect = true
        };
        _downloadClient = new HttpClient(handler, disposeHandler: downloadHttpHandler is null)
        {
            Timeout = TimeSpan.FromMinutes(5)
        };
        _downloadClient.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("Synora", AppMetadata.ReleaseVersion));

        _settings = _settingsStore.Load();
    }

    public event EventHandler<UpdateStatusSnapshot>? StatusChanged;

    public UpdateSettings GetSettings()
    {
        lock (_syncLock)
        {
            return _settings;
        }
    }

    public UpdateStatusSnapshot GetStatusSnapshot()
    {
        lock (_syncLock)
        {
            return CreateSnapshotLocked();
        }
    }

    public bool UpdatePreferences(
        bool autoCheckForUpdates,
        bool autoDownloadUpdates,
        bool autoInstallUpdates,
        bool includePrereleases,
        out string? errorMessage)
    {
        UpdateSettings updated;
        lock (_syncLock)
        {
            updated = _settings with
            {
                AutoCheckForUpdates = autoCheckForUpdates,
                AutoDownloadUpdates = autoDownloadUpdates,
                AutoInstallUpdates = autoInstallUpdates,
                IncludePrereleases = includePrereleases
            };
            _settings = updated;
        }

        bool saved = _settingsStore.Save(updated, out errorMessage);
        _logger.Info(
            "Updates",
            $"Saved update preferences (AutoCheck={autoCheckForUpdates}, AutoDownload={autoDownloadUpdates}, AutoInstall={autoInstallUpdates}, Prereleases={includePrereleases}).");
        EmitStatusChanged();
        return saved;
    }

    /// <summary>
    /// Runs an automatic startup check if enabled by user preferences.
    /// </summary>
    public async Task RunStartupCheckIfEnabledAsync(CancellationToken cancellationToken = default)
    {
        UpdateSettings prefs = GetSettings();
        if (!prefs.AutoCheckForUpdates)
        {
            _logger.Info("Updates", "Automatic update check is disabled; skipping startup check.");
            return;
        }

        await CheckForUpdatesAsync(isAutomatic: true, cancellationToken).ConfigureAwait(false);
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        bool isAutomatic = false,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        UpdateSettings prefs;
        string currentVersion = _currentVersionProvider();

        lock (_syncLock)
        {
            if (_state is UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing)
            {
                return new UpdateCheckResult(false, _availableRelease is not null, _availableRelease, "An update operation is already in progress.");
            }

            prefs = _settings;
            _state = UpdateState.Checking;
            _statusBadgeText = "Checking...";
            _statusMessage = "Checking GitHub Releases for a newer version of Synora...";
            _errorMessage = null;
        }

        EmitStatusChanged();

        UpdateCheckResult result = await _releaseClient
            .GetLatestReleaseAsync(currentVersion, prefs.IncludePrereleases, cancellationToken)
            .ConfigureAwait(false);

        DateTimeOffset checkedUtc = DateTimeOffset.UtcNow;
        UpdateSettings updatedSettings;
        lock (_syncLock)
        {
            updatedSettings = _settings with { LastCheckedUtc = checkedUtc };
            _settings = updatedSettings;

            if (!result.Success)
            {
                _state = UpdateState.Error;
                _statusBadgeText = result.IsOfflineOrNetworkError ? "Offline" : "Check Failed";
                _statusMessage = result.Message;
                _errorMessage = result.Message;
            }
            else if (result.IsUpdateAvailable && result.Release is not null)
            {
                bool isNewerThanPrevious = _availableRelease is null
                    || !string.Equals(_availableRelease.TagName, result.Release.TagName, StringComparison.OrdinalIgnoreCase);

                _availableRelease = result.Release;
                if (isNewerThanPrevious)
                {
                    _downloadedPackagePath = null;
                    _downloadProgressPercent = 0;
                    _bannerDismissedForSession = false;
                }

                _state = !string.IsNullOrWhiteSpace(_downloadedPackagePath) && File.Exists(_downloadedPackagePath)
                    ? UpdateState.ReadyToInstall
                    : UpdateState.UpdateAvailable;
                _statusBadgeText = _state == UpdateState.ReadyToInstall ? "Ready to Install" : "Update Available";
                _statusMessage = result.Message;
                _errorMessage = null;
            }
            else
            {
                _availableRelease = null;
                _downloadedPackagePath = null;
                _downloadProgressPercent = 0;
                _state = UpdateState.UpToDate;
                _statusBadgeText = "Up to Date";
                _statusMessage = result.Message;
                _errorMessage = null;
            }
        }

        _settingsStore.Save(updatedSettings, out _);
        EmitStatusChanged();

        // Honor automatic download / install preferences when a newer update is discovered.
        if (result.Success && result.IsUpdateAvailable && result.Release is not null && isAutomatic)
        {
            UpdateSettings latestPrefs = GetSettings();
            bool isPostponed = string.Equals(
                latestPrefs.PostponedVersion,
                result.Release.TagName,
                StringComparison.OrdinalIgnoreCase);

            if (latestPrefs.AutoDownloadUpdates && !isPostponed)
            {
                UpdateDownloadResult dl = await DownloadUpdateAsync(cancellationToken).ConfigureAwait(false);
                if (dl.Success && latestPrefs.AutoInstallUpdates)
                {
                    await InstallUpdateAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return result;
    }

    public async Task<UpdateDownloadResult> DownloadUpdateAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        GitHubReleaseInfo? release;
        lock (_syncLock)
        {
            release = _availableRelease;
            if (release is null)
            {
                return new UpdateDownloadResult(false, null, null, "No available update to download.");
            }

            if (_state is UpdateState.Downloading or UpdateState.Installing)
            {
                return new UpdateDownloadResult(false, null, null, "An update download or installation is already in progress.");
            }

            _state = UpdateState.Downloading;
            _statusBadgeText = "Downloading...";
            _statusMessage = $"Downloading {release.MsixAssetName}...";
            _errorMessage = null;
            _downloadProgressPercent = 0;
        }

        EmitStatusChanged();

        if (!GitHubReleaseClient.IsTrustedHttpsUrl(release.MsixDownloadUrl))
        {
            return FailDownload("Rejected untrusted or non-HTTPS download URL.");
        }

        string? expectedSha256 = null;
        if (!string.IsNullOrWhiteSpace(release.ChecksumsDownloadUrl))
        {
            string? checksumsText = await _releaseClient
                .DownloadTextAssetAsync(release.ChecksumsDownloadUrl, cancellationToken)
                .ConfigureAwait(false);
            expectedSha256 = UpdatePackageVerifier.ExtractExpectedSha256(checksumsText, release.MsixAssetName);
        }

        Directory.CreateDirectory(_downloadDirectory);
        string safeFileName = Path.GetFileName(release.MsixAssetName);
        string targetPath = Path.Combine(_downloadDirectory, safeFileName);
        string tempPath = targetPath + ".downloading";

        try
        {
            using HttpResponseMessage response = await _downloadClient
                .GetAsync(release.MsixDownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return FailDownload($"Download failed (HTTP {(int)response.StatusCode}).");
            }

            long totalBytes = response.Content.Headers.ContentLength ?? release.MsixAssetSizeBytes;
            long bytesReadTotal = 0;
            int lastReportedPercent = -1;

            await using (Stream remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (FileStream localStream = new(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await remoteStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await localStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    bytesReadTotal += read;

                    if (totalBytes > 0)
                    {
                        int pct = (int)Math.Clamp((bytesReadTotal * 100L) / totalBytes, 0, 100);
                        if (pct != lastReportedPercent && (pct == 100 || pct - lastReportedPercent >= 5))
                        {
                            lastReportedPercent = pct;
                            lock (_syncLock)
                            {
                                _downloadProgressPercent = pct;
                                _statusMessage = $"Downloading {release.MsixAssetName} ({pct}%)...";
                            }

                            EmitStatusChanged();
                        }
                    }
                }
            }

            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
            }

            File.Move(tempPath, targetPath);

            // Mandatory defense-in-depth verification before allowing installation.
            UpdatePackageValidationResult validation = _packageVerifier.VerifyPackage(targetPath, release, expectedSha256);
            if (!validation.IsValid)
            {
                TryDeleteFile(targetPath);
                _logger.Warning("Updates", $"Rejected downloaded package '{safeFileName}': {validation.Message}");
                return FailDownload(validation.Message, validation);
            }

            lock (_syncLock)
            {
                _downloadedPackagePath = targetPath;
                _downloadProgressPercent = 100;
                _state = UpdateState.ReadyToInstall;
                _statusBadgeText = "Ready to Install";
                _statusMessage = $"Synora {release.TagName} downloaded and verified. Ready to install.";
                _errorMessage = null;
            }

            _logger.Info("Updates", $"Downloaded and verified '{safeFileName}' (SHA256={validation.ActualSha256}).");
            EmitStatusChanged();
            return new UpdateDownloadResult(true, targetPath, validation, "Update downloaded and verified.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryDeleteFile(tempPath);
            lock (_syncLock)
            {
                _state = _availableRelease is not null ? UpdateState.UpdateAvailable : UpdateState.Idle;
                _statusBadgeText = "Update Available";
                _statusMessage = "Update download was canceled.";
                _downloadProgressPercent = 0;
            }

            EmitStatusChanged();
            return new UpdateDownloadResult(false, null, null, "Update download was canceled.", IsCanceled: true);
        }
        catch (Exception ex)
        {
            TryDeleteFile(tempPath);
            _logger.Warning("Updates", $"Failed downloading update package: {ex.GetType().Name}.");
            return FailDownload($"Could not download update package ({ex.GetType().Name}).");
        }
    }

    public async Task<UpdateInstallResult> InstallUpdateAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        GitHubReleaseInfo? release;
        string? localPath;

        lock (_syncLock)
        {
            release = _availableRelease;
            localPath = _downloadedPackagePath;
            if (release is null)
            {
                return new UpdateInstallResult(false, false, false, "No verified update is available to install.");
            }
        }

        // Download & verify first if not yet downloaded locally.
        if (string.IsNullOrWhiteSpace(localPath) || !File.Exists(localPath))
        {
            UpdateDownloadResult dl = await DownloadUpdateAsync(cancellationToken).ConfigureAwait(false);
            if (!dl.Success || string.IsNullOrWhiteSpace(dl.LocalPackagePath))
            {
                return new UpdateInstallResult(false, false, dl.IsCanceled, dl.Message);
            }

            localPath = dl.LocalPackagePath;
        }

        lock (_syncLock)
        {
            _state = UpdateState.Installing;
            _statusBadgeText = "Installing...";
            _statusMessage = $"Launching Windows App Installer for Synora {release.TagName}...";
            _errorMessage = null;
        }

        EmitStatusChanged();

        UpdateInstallResult result = await _installer.InstallUpdateAsync(localPath, release, cancellationToken).ConfigureAwait(false);

        lock (_syncLock)
        {
            if (result.Success)
            {
                bool stillOldVersion = UpdateVersionComparer.IsNewerVersion(_currentVersionProvider(), release.TagName);
                _state = result.RequiresRestart || stillOldVersion
                    ? UpdateState.InstallPendingRestart
                    : UpdateState.UpToDate;
                _statusBadgeText = _state == UpdateState.InstallPendingRestart ? "Restart Required" : "Up to Date";
                _statusMessage = result.Message;
                _errorMessage = null;
            }
            else if (result.WasCanceled)
            {
                _state = UpdateState.ReadyToInstall;
                _statusBadgeText = "Ready to Install";
                _statusMessage = "Installation canceled. You can install the verified update anytime.";
                _errorMessage = null;
            }
            else
            {
                _state = UpdateState.Error;
                _statusBadgeText = "Install Failed";
                _statusMessage = result.Message;
                _errorMessage = result.Message;
            }
        }

        EmitStatusChanged();
        return result;
    }

    public void PostponeCurrentUpdate()
    {
        UpdateSettings? toSave = null;
        lock (_syncLock)
        {
            if (_availableRelease is not null)
            {
                _settings = _settings with { PostponedVersion = _availableRelease.TagName };
                toSave = _settings;
                _bannerDismissedForSession = true;
                _statusMessage = $"Reminder postponed for Synora {_availableRelease.TagName}. You can still install anytime from Settings.";
            }
        }

        if (toSave is not null)
        {
            _settingsStore.Save(toSave, out _);
        }

        EmitStatusChanged();
    }

    public void DismissInAppBanner()
    {
        lock (_syncLock)
        {
            _bannerDismissedForSession = true;
        }

        EmitStatusChanged();
    }

    private UpdateDownloadResult FailDownload(string message, UpdatePackageValidationResult? validation = null)
    {
        lock (_syncLock)
        {
            _state = UpdateState.Error;
            _statusBadgeText = "Verification Failed";
            _statusMessage = message;
            _errorMessage = message;
            _downloadProgressPercent = 0;
        }

        EmitStatusChanged();
        return new UpdateDownloadResult(false, null, validation, message);
    }

    private UpdateStatusSnapshot CreateSnapshotLocked()
    {
        bool isPostponed = _availableRelease is not null
            && string.Equals(_settings.PostponedVersion, _availableRelease.TagName, StringComparison.OrdinalIgnoreCase);

        bool showBanner = _availableRelease is not null
            && _state is UpdateState.UpdateAvailable or UpdateState.ReadyToInstall
            && !isPostponed
            && !_bannerDismissedForSession;

        return new UpdateStatusSnapshot(
            State: _state,
            CurrentVersion: _currentVersionProvider(),
            LatestVersion: _availableRelease?.TagName,
            StatusBadgeText: _statusBadgeText,
            StatusMessage: _statusMessage,
            ErrorMessage: _errorMessage,
            LastCheckedUtc: _settings.LastCheckedUtc,
            AvailableRelease: _availableRelease,
            DownloadProgressPercent: _downloadProgressPercent,
            DownloadedPackagePath: _downloadedPackagePath,
            ShowInAppBanner: showBanner);
    }

    private void EmitStatusChanged()
    {
        UpdateStatusSnapshot snapshot;
        lock (_syncLock)
        {
            if (_isDisposed)
            {
                return;
            }

            snapshot = CreateSnapshotLocked();
        }

        StatusChanged?.Invoke(this, snapshot);
    }

    private static string ResolveDefaultDownloadDirectory()
    {
        if (AppMetadata.HasPackageIdentity())
        {
            try
            {
                return Path.Combine(ApplicationData.Current.TemporaryFolder.Path, "Updates");
            }
            catch
            {
                // Fall back to user temp folder.
            }
        }

        return Path.Combine(Path.GetTempPath(), "SynoraUpdates");
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
        }

        _downloadClient.Dispose();
        if (_releaseClient is IDisposable disposableClient)
        {
            disposableClient.Dispose();
        }
    }
}
