using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Synora.Configuration;
using Synora.Logging;
using Synora.Models;
using Synora.Services;

namespace Synora.ViewModels;

/// <summary>
/// ViewModel backing the Synora main window, permission workflow, and notification capture engine.
/// </summary>
public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly NotificationPermissionService _permissionService;
    private readonly NotificationCaptureService _captureService;
    private readonly NtfySettingsStore _settingsStore;
    private readonly NtfyCredentialStore _credentialStore;
    private readonly NotificationForwardingCoordinator _forwardingCoordinator;
    private readonly LaunchBehaviorSettingsStore _launchSettingsStore;
    private readonly WindowsStartupService _windowsStartupService;
    private readonly NotificationFilteringService _filteringService;
    private readonly RelaySettingsStore _relaySettingsStore;
    private readonly RelayCredentialStore _relayCredentialStore;
    private readonly RelayDeliveryService _relayDeliveryService;
    private readonly AppUpdateService? _updateService;
    private readonly AppLogger _logger;
    private Action<Action> _uiDispatcher = static action => action();

    private NotificationAccessState _accessState = NotificationAccessState.NotRequested;
    private string _statusBadgeText = "Checking...";
    private string _statusHeadline = "Checking Windows notification access";
    private string _statusExplanation = "Inspecting current Windows UserNotificationListener permissions.";
    private string _rawApiStatus = "Pending";
    private string _lastCheckedDisplay = "—";
    private string _applicationStatus = "Initializing";
    private string _primaryActionText = "Grant Notification Access";
    private bool _isPrimaryActionEnabled = true;
    private bool _showOpenSettingsButton;
    private bool _hasError;
    private string _errorBannerText = string.Empty;
    private bool _isBusy;

    private CaptureEngineState _captureState = CaptureEngineState.Stopped;
    private string _captureStatusBadgeText = "Stopped";
    private string _captureStatusMessage = "Capture engine is stopped.";
    private bool _hasCaptureError;
    private string _captureErrorText = string.Empty;

    private bool _ntfyForwardingEnabled;
    private string _ntfyServerUrl = NtfySettings.DefaultServerUrl;
    private string _ntfyTopic = string.Empty;
    private int _ntfyAuthModeIndex;
    private string _ntfyTokenInput = string.Empty;
    private bool _hasStoredToken;
    private string _authStatusText = "Authentication disabled (no token required).";
    private string? _inMemoryToken;
    private string _deliveryStatusBadgeText = "Disabled";
    private string _deliveryStatusMessage = "Outbound forwarding is disabled.";
    private string _deliveryStatsLabel = "Forwarded: 0  •  Failed: 0";
    private bool _isDeliveryActive;
    private bool _hasDeliveryError;
    private bool _hasDeliveryFeedback;
    private bool _isDeliveryFeedbackError;
    private string _deliveryFeedbackText = string.Empty;
    private bool _isSendingTestNotification;
    private bool _isSavingNtfySettings;
    private bool _isInitialized;
    private bool _isApplyingNtfyToggle;

    private bool _startWithWindows;
    private bool _startMinimizedToTray;
    private bool _autoStartCapture;
    private WindowsStartupStatus _startupStatus = WindowsStartupStatus.Disabled;
    private string _startupStatusBadgeText = "Checking...";
    private string _startupStatusMessage = "Checking Windows startup status...";
    private bool _canToggleStartWithWindows;
    private bool _isUpdatingStartupTask;
    private bool _hasLaunchFeedback;
    private bool _isLaunchFeedbackError;
    private string _launchFeedbackText = string.Empty;
    private bool _isUpdatingLaunchSettings;

    private int _filteringModeIndex;
    private string _filteringModeBadgeText = "All Applications";
    private string _filteringModeExplanation = "All eligible Windows applications may forward live notifications (Phone Link remains excluded).";
    private bool _hasFilterFeedback;
    private bool _isFilterFeedbackError;
    private string _filterFeedbackText = string.Empty;
    private bool _isApplyingFilterSnapshot;

    private string _relayUrl = RelaySettings.DefaultLocalRelayUrl;
    private string _relayStatusBadgeText = "Not Checked";
    private bool _isRelayConnected;
    private bool _isRelayBusy;
    private bool _isPairingActive;
    private string _pairingManualCode = string.Empty;
    private string _pairingExpiryText = string.Empty;
    private string _pairingStatusText = "Pair an iPhone to connect it with this Windows PC via Synora Relay.";
    private byte[]? _pairingQrPngBytes;
    private string? _activePairingSessionId;
    private CancellationTokenSource? _pairingPollCts;
    private RelaySettings _relaySettings = RelaySettings.Default;
    private string? _inMemoryRelayToken;
    private bool _isPairedToIos;
    private string _pairedIosDeviceName = string.Empty;
    private string _pairedIosDeviceId = string.Empty;
    private string _pairedAtDisplay = string.Empty;
    private bool _isRelayForwardingEnabled;
    private bool _hasRelayFeedback;
    private bool _isRelayFeedbackError;
    private string _relayFeedbackText = string.Empty;

    private UpdateState _updateState = UpdateState.Idle;
    private string _updateStatusBadgeText = "Not Checked";
    private string _updateStatusMessage = "Check for updates to see if a newer version of Synora is available.";
    private string _latestAvailableVersionDisplay = "—";
    private string _lastUpdateCheckedDisplay = "Never";
    private string _updateReleaseNotes = string.Empty;
    private string _updatePublishedDateDisplay = string.Empty;
    private string _updateReleaseHtmlUrl = $"https://github.com/{GitHubReleaseClient.DefaultRepository}/releases";
    private string _updateReleaseKindLabel = string.Empty;
    private bool _isUpdateAvailable;
    private bool _isUpdateBusy;
    private bool _isUpdateDownloading;
    private double _updateDownloadProgress;
    private bool _hasDownloadedUpdate;
    private bool _hasUpdateError;
    private string _updateErrorText = string.Empty;
    private bool _showInAppUpdateBanner;
    private string _inAppUpdateBannerText = string.Empty;
    private bool _autoCheckForUpdates = true;
    private bool _autoDownloadUpdates = true;
    private bool _autoInstallUpdates;
    private bool _includePrereleaseUpdates;
    private bool _isApplyingUpdateSettings;

    public MainViewModel(
        NotificationPermissionService permissionService,
        NotificationCaptureService captureService,
        NtfySettingsStore settingsStore,
        NtfyCredentialStore credentialStore,
        NotificationForwardingCoordinator forwardingCoordinator,
        LaunchBehaviorSettingsStore launchSettingsStore,
        WindowsStartupService windowsStartupService,
        NotificationFilteringService filteringService,
        RelaySettingsStore relaySettingsStore,
        RelayCredentialStore relayCredentialStore,
        RelayDeliveryService relayDeliveryService,
        AppLogger logger,
        AppUpdateService? updateService = null)
    {
        _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
        _captureService = captureService ?? throw new ArgumentNullException(nameof(captureService));
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _credentialStore = credentialStore ?? throw new ArgumentNullException(nameof(credentialStore));
        _forwardingCoordinator = forwardingCoordinator ?? throw new ArgumentNullException(nameof(forwardingCoordinator));
        _launchSettingsStore = launchSettingsStore ?? throw new ArgumentNullException(nameof(launchSettingsStore));
        _windowsStartupService = windowsStartupService ?? throw new ArgumentNullException(nameof(windowsStartupService));
        _filteringService = filteringService ?? throw new ArgumentNullException(nameof(filteringService));
        _relaySettingsStore = relaySettingsStore ?? throw new ArgumentNullException(nameof(relaySettingsStore));
        _relayCredentialStore = relayCredentialStore ?? throw new ArgumentNullException(nameof(relayCredentialStore));
        _relayDeliveryService = relayDeliveryService ?? throw new ArgumentNullException(nameof(relayDeliveryService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _updateService = updateService;

        AppVersion = AppMetadata.GetDisplayVersion();
        PackageIdentityDisplay = AppMetadata.GetPackageFamilyName();
        LogFilePath = _logger.LogFilePath;

        _captureService.StatusChanged += OnCaptureStatusChanged;
        _captureService.NotificationCaptured += OnNotificationCaptured;
        _captureService.NotificationUpdated += OnNotificationUpdated;
        _captureService.NotificationRemoved += OnNotificationRemoved;
        _forwardingCoordinator.DeliveryStatusChanged += OnDeliveryStatusChanged;
        _filteringService.SettingsChanged += OnFilterSettingsChanged;
        if (_updateService is not null)
        {
            _updateService.StatusChanged += OnUpdateStatusChanged;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string AppName => AppMetadata.AppName;
    public string Tagline => AppMetadata.Tagline;
    public string AppVersion { get; }
    public string PackageIdentityDisplay { get; }
    public string LogFilePath { get; }

    public ObservableCollection<CapturedNotification> CapturedNotifications { get; } = [];
    public ObservableCollection<DiscoveredAppItemViewModel> DiscoveredApplications { get; } = [];

    public int FilteringModeIndex
    {
        get => _filteringModeIndex;
        set
        {
            if (SetProperty(ref _filteringModeIndex, value) && _isInitialized && !_isApplyingFilterSnapshot)
            {
                NotificationFilteringMode targetMode = value switch
                {
                    1 => NotificationFilteringMode.Allowlist,
                    2 => NotificationFilteringMode.Blocklist,
                    _ => NotificationFilteringMode.AllApplications
                };

                if (!_filteringService.SetMode(targetMode, out string? error))
                {
                    ShowFilterFeedback(isError: true, error ?? "Could not save notification filtering mode.");
                }
                else if (targetMode == NotificationFilteringMode.AllApplications
                         && _filteringService.GetSnapshot().Applications.Any(a => a.Rule == ApplicationForwardingRule.Block))
                {
                    ShowFilterFeedback(
                        isError: false,
                        "All applications mode active — all eligible apps now forward. Saved Block rules remain stored and take effect in Blocklist mode.");
                }
                else
                {
                    HasFilterFeedback = false;
                }
            }
        }
    }

    public string FilteringModeBadgeText
    {
        get => _filteringModeBadgeText;
        private set => SetProperty(ref _filteringModeBadgeText, value);
    }

    public string FilteringModeExplanation
    {
        get => _filteringModeExplanation;
        private set => SetProperty(ref _filteringModeExplanation, value);
    }

    public string DiscoveredAppsCountLabel => DiscoveredApplications.Count == 1
        ? "1 app"
        : $"{DiscoveredApplications.Count} apps";

    public bool HasDiscoveredApps => DiscoveredApplications.Count > 0;
    public bool IsDiscoveredAppsEmpty => DiscoveredApplications.Count == 0;

    public bool HasFilterFeedback
    {
        get => _hasFilterFeedback;
        private set => SetProperty(ref _hasFilterFeedback, value);
    }

    public bool IsFilterFeedbackError
    {
        get => _isFilterFeedbackError;
        private set => SetProperty(ref _isFilterFeedbackError, value);
    }

    public string FilterFeedbackText
    {
        get => _filterFeedbackText;
        private set => SetProperty(ref _filterFeedbackText, value);
    }

    public string RelayUrl
    {
        get => _relayUrl;
        set => SetProperty(ref _relayUrl, value);
    }

    public string RelayStatusBadgeText
    {
        get => _relayStatusBadgeText;
        private set => SetProperty(ref _relayStatusBadgeText, value);
    }

    public bool IsRelayConnected
    {
        get => _isRelayConnected;
        private set => SetProperty(ref _isRelayConnected, value);
    }

    public bool IsRelayBusy
    {
        get => _isRelayBusy;
        private set => SetProperty(ref _isRelayBusy, value);
    }

    public bool IsPairingActive
    {
        get => _isPairingActive;
        private set
        {
            if (SetProperty(ref _isPairingActive, value))
            {
                OnPropertyChanged(nameof(CanStartPairing));
            }
        }
    }

    public bool CanStartPairing => !_isRelayBusy && !_isPairingActive;

    public string PairingManualCode
    {
        get => _pairingManualCode;
        private set => SetProperty(ref _pairingManualCode, value);
    }

    public string PairingExpiryText
    {
        get => _pairingExpiryText;
        private set => SetProperty(ref _pairingExpiryText, value);
    }

    public string PairingStatusText
    {
        get => _pairingStatusText;
        private set => SetProperty(ref _pairingStatusText, value);
    }

    public byte[]? PairingQrPngBytes
    {
        get => _pairingQrPngBytes;
        private set => SetProperty(ref _pairingQrPngBytes, value);
    }

    public bool IsPairedToIos
    {
        get => _isPairedToIos;
        private set => SetProperty(ref _isPairedToIos, value);
    }

    public string PairedIosDeviceName
    {
        get => _pairedIosDeviceName;
        private set => SetProperty(ref _pairedIosDeviceName, value);
    }

    public string PairedIosDeviceId
    {
        get => _pairedIosDeviceId;
        private set => SetProperty(ref _pairedIosDeviceId, value);
    }

    public string PairedAtDisplay
    {
        get => _pairedAtDisplay;
        private set => SetProperty(ref _pairedAtDisplay, value);
    }

    public bool IsRelayForwardingEnabled
    {
        get => _isRelayForwardingEnabled;
        set
        {
            if (SetProperty(ref _isRelayForwardingEnabled, value) && _isInitialized)
            {
                _relaySettings = _relaySettings with { IsRelayForwardingEnabled = value };
                _relaySettingsStore.Save(_relaySettings, out _);
            }
        }
    }

    public (RelaySettings Settings, string? AccessToken) GetCurrentRelayState() =>
        (_relaySettings, _inMemoryRelayToken);

    public bool HasRelayFeedback
    {
        get => _hasRelayFeedback;
        private set => SetProperty(ref _hasRelayFeedback, value);
    }

    public bool IsRelayFeedbackError
    {
        get => _isRelayFeedbackError;
        private set => SetProperty(ref _isRelayFeedbackError, value);
    }

    public string RelayFeedbackText
    {
        get => _relayFeedbackText;
        private set => SetProperty(ref _relayFeedbackText, value);
    }

    public async Task CheckRelayConnectionAsync()
    {
        IsRelayBusy = true;
        OnPropertyChanged(nameof(CanStartPairing));
        try
        {
            RelayHealthResult health = await _relayDeliveryService.CheckHealthAsync(
                RelayUrl,
                _relaySettings.AllowInsecureLoopbackHttp);
            IsRelayConnected = health.IsHealthy;
            RelayStatusBadgeText = health.IsHealthy ? "Connected" : "Unreachable";

            if (health.IsHealthy)
            {
                if (RelaySettings.TryNormalizeRelayUrl(RelayUrl, _relaySettings.AllowInsecureLoopbackHttp, out string norm, out _))
                {
                    _relaySettings = _relaySettings with { RelayUrl = norm };
                    _relaySettingsStore.Save(_relaySettings, out _);
                }

                string envSuffix = !string.IsNullOrWhiteSpace(health.ApnsEnvironment) && !string.Equals(health.ApnsEnvironment, "none", StringComparison.OrdinalIgnoreCase)
                    ? $" [{health.ApnsEnvironment}]"
                    : string.Empty;
                string providerLabel = string.Equals(health.DownstreamProvider, "APNs", StringComparison.OrdinalIgnoreCase)
                    ? (health.ApnsConfigured ? $"APNs configured{envSuffix}" : $"APNs not configured{envSuffix}")
                    : (health.DownstreamProvider ?? "Ready");

                if (_relaySettings.IsPaired && !string.IsNullOrWhiteSpace(_inMemoryRelayToken))
                {
                    RelayPairedPeerSummaryResult peer = await _relayDeliveryService.GetPairedDeviceSummaryAsync(
                        _relaySettings,
                        _inMemoryRelayToken);
                    if (peer.Success && !peer.IsPaired)
                    {
                        _relaySettings = _relaySettings with
                        {
                            PairedIosDeviceId = null,
                            PairedIosDeviceName = null,
                            PairedAtUtc = null,
                            IsRelayForwardingEnabled = false
                        };
                        _relaySettingsStore.Save(_relaySettings, out _);
                        ApplyRelaySettingsSnapshot(_relaySettings);
                        PairingStatusText = "Paired iPhone disconnected or revoked on Relay.";
                        ShowRelayFeedback(isError: true, $"Relay reachable ({providerLabel}), but paired iPhone was disconnected or revoked.");
                        return;
                    }
                }

                ShowRelayFeedback(isError: false, $"Relay reachable ({providerLabel}).");
            }
            else
            {
                ShowRelayFeedback(isError: true, health.StatusText);
            }
        }
        finally
        {
            IsRelayBusy = false;
            OnPropertyChanged(nameof(CanStartPairing));
        }
    }

    public async Task StartPairingAsync()
    {
        if (IsRelayBusy || IsPairingActive)
        {
            return;
        }

        IsRelayBusy = true;
        OnPropertyChanged(nameof(CanStartPairing));
        HasRelayFeedback = false;

        try
        {
            if (!RelaySettings.TryNormalizeRelayUrl(RelayUrl, _relaySettings.AllowInsecureLoopbackHttp, out string normalizedUrl, out string? urlError))
            {
                ShowRelayFeedback(isError: true, urlError ?? "Invalid Relay URL.");
                return;
            }

            if (!string.Equals(_relaySettings.RelayUrl, normalizedUrl, StringComparison.OrdinalIgnoreCase))
            {
                _relaySettings = _relaySettings with
                {
                    RelayUrl = normalizedUrl,
                    WindowsDeviceId = null,
                    HasStoredToken = false,
                    PairedIosDeviceId = null,
                    PairedIosDeviceName = null,
                    PairedAtUtc = null
                };
                _inMemoryRelayToken = null;
                _relayCredentialStore.RemoveToken(out _);
            }

            if (!_relaySettings.IsRegistered || string.IsNullOrWhiteSpace(_inMemoryRelayToken))
            {
                RelayDeviceRegistrationResult reg = await _relayDeliveryService.RegisterWindowsDeviceAsync(
                    normalizedUrl,
                    _relaySettings.WindowsDeviceName,
                    _relaySettings.AllowInsecureLoopbackHttp);

                if (!reg.Success || string.IsNullOrWhiteSpace(reg.DeviceId) || string.IsNullOrWhiteSpace(reg.AccessToken))
                {
                    IsRelayConnected = false;
                    RelayStatusBadgeText = "Unreachable";
                    ShowRelayFeedback(isError: true, reg.ErrorMessage ?? "Could not register Windows device with Relay.");
                    return;
                }

                (bool savedCred, string? credErr) = await _relayCredentialStore.SaveTokenAsync(reg.AccessToken);
                if (!savedCred)
                {
                    ShowRelayFeedback(isError: true, credErr ?? "Could not save Relay credential via DPAPI.");
                    return;
                }

                _inMemoryRelayToken = reg.AccessToken;
                _relaySettings = _relaySettings with
                {
                    RelayUrl = normalizedUrl,
                    WindowsDeviceId = reg.DeviceId,
                    HasStoredToken = true
                };
                _relaySettingsStore.Save(_relaySettings, out _);
            }

            IsRelayConnected = true;
            RelayStatusBadgeText = "Connected";

            RelayPairingInitiationResult init = await _relayDeliveryService.InitiatePairingAsync(
                _relaySettings,
                _inMemoryRelayToken!);

            if (!init.Success || init.Payload is null || init.QrUri is null)
            {
                ShowRelayFeedback(isError: true, init.ErrorMessage ?? "Could not initiate pairing session.");
                return;
            }

            _activePairingSessionId = init.Payload.PairingSessionId;
            PairingManualCode = init.Payload.ManualCode ?? string.Empty;
            PairingExpiryText = $"Expires at {init.Payload.ExpiresUtc.ToLocalTime():HH:mm:ss}";
            PairingStatusText = "Waiting for iPhone to scan the QR code...";
            PairingQrPngBytes = QrCodeService.GeneratePngBytes(init.QrUri);
            IsPairingActive = true;

            StartPairingPolling(_activePairingSessionId);
        }
        finally
        {
            IsRelayBusy = false;
            OnPropertyChanged(nameof(CanStartPairing));
        }
    }

    public async Task RefreshPairingStatusAsync()
    {
        if (string.IsNullOrWhiteSpace(_activePairingSessionId) || string.IsNullOrWhiteSpace(_inMemoryRelayToken))
        {
            return;
        }

        RelayPairingStatusResult status = await _relayDeliveryService.GetPairingStatusAsync(
            _relaySettings,
            _inMemoryRelayToken,
            _activePairingSessionId);

        if (!status.Success)
        {
            ShowRelayFeedback(isError: true, status.ErrorMessage ?? "Failed to refresh pairing status.");
            return;
        }

        if (string.Equals(status.Status, "Completed", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(status.PairedIosDeviceId))
        {
            StopPairingPolling();
            IsPairingActive = false;
            PairingQrPngBytes = null;
            _activePairingSessionId = null;

            _relaySettings = _relaySettings with
            {
                PairedIosDeviceId = status.PairedIosDeviceId,
                PairedIosDeviceName = string.IsNullOrWhiteSpace(status.PairedIosDeviceName) ? "iPhone" : status.PairedIosDeviceName,
                PairedAtUtc = DateTimeOffset.UtcNow
            };
            _relaySettingsStore.Save(_relaySettings, out _);
            ApplyRelaySettingsSnapshot(_relaySettings);
            PairingStatusText = $"Paired with {_relaySettings.PairedIosDeviceName}.";
            ShowRelayFeedback(isError: false, $"Successfully paired with {_relaySettings.PairedIosDeviceName}.");
        }
        else if (status.Status is "Expired" or "LockedOut" or "Canceled")
        {
            StopPairingPolling();
            IsPairingActive = false;
            PairingQrPngBytes = null;
            _activePairingSessionId = null;
            PairingStatusText = $"Pairing session {status.Status.ToLowerInvariant()}.";
            ShowRelayFeedback(isError: true, $"Pairing session {status.Status.ToLowerInvariant()}. Start a new session to pair.");
        }
    }

    public async Task CancelPairingAsync()
    {
        StopPairingPolling();
        string? sessionId = _activePairingSessionId;
        _activePairingSessionId = null;
        IsPairingActive = false;
        PairingQrPngBytes = null;
        PairingManualCode = string.Empty;
        PairingExpiryText = string.Empty;
        PairingStatusText = "Pairing canceled.";

        if (!string.IsNullOrWhiteSpace(sessionId) && !string.IsNullOrWhiteSpace(_inMemoryRelayToken))
        {
            await _relayDeliveryService.CancelPairingAsync(_relaySettings, _inMemoryRelayToken, sessionId);
        }
    }

    public async Task DisconnectPairedDeviceAsync()
    {
        if (!_relaySettings.IsPaired)
        {
            return;
        }

        IsRelayBusy = true;
        OnPropertyChanged(nameof(CanStartPairing));
        try
        {
            if (!string.IsNullOrWhiteSpace(_inMemoryRelayToken) && !string.IsNullOrWhiteSpace(_relaySettings.PairedIosDeviceId))
            {
                await _relayDeliveryService.RevokeDeviceAsync(
                    _relaySettings,
                    _inMemoryRelayToken,
                    _relaySettings.PairedIosDeviceId);
            }

            _relaySettings = _relaySettings with
            {
                PairedIosDeviceId = null,
                PairedIosDeviceName = null,
                PairedAtUtc = null,
                IsRelayForwardingEnabled = false
            };
            _relaySettingsStore.Save(_relaySettings, out _);
            ApplyRelaySettingsSnapshot(_relaySettings);
            PairingStatusText = "Paired iPhone disconnected and revoked.";
            ShowRelayFeedback(isError: false, "Paired iPhone revoked and disconnected.");
        }
        finally
        {
            IsRelayBusy = false;
            OnPropertyChanged(nameof(CanStartPairing));
        }
    }

    public Task ResetRelayConfigurationAsync()
    {
        StopPairingPolling();
        _activePairingSessionId = null;
        IsPairingActive = false;
        PairingQrPngBytes = null;
        PairingManualCode = string.Empty;
        PairingExpiryText = string.Empty;
        _inMemoryRelayToken = null;
        _relayCredentialStore.RemoveToken(out _);
        _relaySettings = RelaySettings.Default;
        _relaySettingsStore.Save(_relaySettings, out _);
        IsRelayConnected = false;
        RelayStatusBadgeText = "Not Checked";
        ApplyRelaySettingsSnapshot(_relaySettings);
        PairingStatusText = "Relay configuration reset. Pair an iPhone when ready.";
        ShowRelayFeedback(isError: false, "Relay configuration and stored Windows device token were reset.");
        return Task.CompletedTask;
    }

    private void StartPairingPolling(string sessionId)
    {
        StopPairingPolling();
        _pairingPollCts = new CancellationTokenSource();
        CancellationToken token = _pairingPollCts.Token;

        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(3), token);
                    if (token.IsCancellationRequested)
                    {
                        break;
                    }

                    await RefreshPairingStatusAsync();
                    if (!IsPairingActive)
                    {
                        break;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Continue polling until expiry or cancel.
                }
            }
        }, token);
    }

    private void StopPairingPolling()
    {
        if (_pairingPollCts is not null)
        {
            _pairingPollCts.Cancel();
            _pairingPollCts.Dispose();
            _pairingPollCts = null;
        }
    }

    private void ApplyRelaySettingsSnapshot(RelaySettings settings)
    {
        RelayUrl = settings.RelayUrl;
        _isRelayForwardingEnabled = settings.IsRelayForwardingEnabled;
        OnPropertyChanged(nameof(IsRelayForwardingEnabled));
        IsPairedToIos = settings.IsPaired;
        PairedIosDeviceName = settings.PairedIosDeviceName ?? string.Empty;
        PairedIosDeviceId = settings.PairedIosDeviceId ?? string.Empty;
        PairedAtDisplay = settings.PairedAtUtc.HasValue
            ? $"Paired {settings.PairedAtUtc.Value.ToLocalTime():g}"
            : string.Empty;
    }

    private void ShowRelayFeedback(bool isError, string message)
    {
        HasRelayFeedback = true;
        IsRelayFeedbackError = isError;
        RelayFeedbackText = message;
    }

    public void SetAppRule(string appKey, ApplicationForwardingRule rule)
    {
        string appLabel = ResolveAppDisplayName(appKey);

        if (!_filteringService.SetApplicationRule(appKey, rule, out string? error, out bool switchedToBlocklist))
        {
            ShowFilterFeedback(isError: true, error ?? "Could not update application rule.");
            return;
        }

        NotificationFilteringMode currentMode = _filteringService.GetSnapshot().Mode;

        if (switchedToBlocklist)
        {
            ShowFilterFeedback(
                isError: false,
                $"Blocked {appLabel} and switched Filtering Mode to Blocklist. All other eligible applications continue forwarding.");
        }
        else if (rule == ApplicationForwardingRule.Block)
        {
            ShowFilterFeedback(
                isError: false,
                $"Blocked {appLabel} • Notifications excluded.");
        }
        else if (rule == ApplicationForwardingRule.Allow)
        {
            ShowFilterFeedback(
                isError: false,
                currentMode == NotificationFilteringMode.AllApplications
                    ? $"Saved Allow rule for {appLabel} (switch Filtering Mode to Allowlist to forward only allowed apps)."
                    : $"Allowed {appLabel} • Notifications will forward.");
        }
        else
        {
            HasFilterFeedback = false;
        }
    }

    public void ResetAppRule(string appKey)
    {
        string appLabel = ResolveAppDisplayName(appKey);

        if (!_filteringService.ResetApplicationRule(appKey, out string? error))
        {
            ShowFilterFeedback(isError: true, error ?? "Could not reset application rule.");
            return;
        }

        ShowFilterFeedback(isError: false, $"Reset forwarding rule for {appLabel} to mode default.");
    }

    private string ResolveAppDisplayName(string? appKey)
    {
        if (string.IsNullOrWhiteSpace(appKey))
        {
            return "application";
        }

        string trimmed = appKey.Trim();
        KnownNotificationApplication? match = _filteringService
            .GetSnapshot()
            .Applications
            .FirstOrDefault(a => string.Equals(a.AppKey, trimmed, StringComparison.OrdinalIgnoreCase));

        return !string.IsNullOrWhiteSpace(match?.DisplayName) ? match.DisplayName : trimmed;
    }

    private void OnFilterSettingsChanged(object? sender, NotificationFilterSettings snapshot)
    {
        _uiDispatcher(() => ApplyFilterSnapshot(snapshot));
    }

    private void ApplyFilterSnapshot(NotificationFilterSettings snapshot)
    {
        _isApplyingFilterSnapshot = true;
        try
        {
            _filteringModeIndex = (int)snapshot.Mode;
            OnPropertyChanged(nameof(FilteringModeIndex));

            (FilteringModeBadgeText, FilteringModeExplanation) = snapshot.Mode switch
            {
                NotificationFilteringMode.Allowlist => (
                    "Allowlist",
                    "Only explicitly allowed applications forward live notifications. Unlisted or unidentified apps are filtered out. Phone Link is always excluded."),

                NotificationFilteringMode.Blocklist => (
                    "Blocklist",
                    "All eligible applications forward except those explicitly blocked below. Unidentified apps are permitted unless excluded. Phone Link is always excluded."),

                _ => (
                    "All Applications",
                    "All eligible Windows applications forward live notifications (Phone Link remains excluded). Saved per-app rules take effect when Allowlist or Blocklist mode is selected.")
            };

            DiscoveredApplications.Clear();
            foreach (KnownNotificationApplication app in snapshot.Applications)
            {
                DiscoveredApplications.Add(new DiscoveredAppItemViewModel(app, snapshot.Mode));
            }

            OnPropertyChanged(nameof(DiscoveredAppsCountLabel));
            OnPropertyChanged(nameof(HasDiscoveredApps));
            OnPropertyChanged(nameof(IsDiscoveredAppsEmpty));
        }
        finally
        {
            _isApplyingFilterSnapshot = false;
        }
    }

    private void ShowFilterFeedback(bool isError, string message)
    {
        HasFilterFeedback = true;
        IsFilterFeedbackError = isError;
        FilterFeedbackText = message;
    }

    public NotificationAccessState AccessState
    {
        get => _accessState;
        private set => SetProperty(ref _accessState, value);
    }

    public string StatusBadgeText
    {
        get => _statusBadgeText;
        private set => SetProperty(ref _statusBadgeText, value);
    }

    public string StatusHeadline
    {
        get => _statusHeadline;
        private set => SetProperty(ref _statusHeadline, value);
    }

    public string StatusExplanation
    {
        get => _statusExplanation;
        private set => SetProperty(ref _statusExplanation, value);
    }

    public string RawApiStatus
    {
        get => _rawApiStatus;
        private set => SetProperty(ref _rawApiStatus, value);
    }

    public string LastCheckedDisplay
    {
        get => _lastCheckedDisplay;
        private set => SetProperty(ref _lastCheckedDisplay, value);
    }

    public string ApplicationStatus
    {
        get => _applicationStatus;
        private set => SetProperty(ref _applicationStatus, value);
    }

    public string PrimaryActionText
    {
        get => _primaryActionText;
        private set => SetProperty(ref _primaryActionText, value);
    }

    public bool IsPrimaryActionEnabled
    {
        get => _isPrimaryActionEnabled;
        private set => SetProperty(ref _isPrimaryActionEnabled, value);
    }

    public bool ShowOpenSettingsButton
    {
        get => _showOpenSettingsButton;
        private set => SetProperty(ref _showOpenSettingsButton, value);
    }

    public bool HasError
    {
        get => _hasError;
        private set => SetProperty(ref _hasError, value);
    }

    public string ErrorBannerText
    {
        get => _errorBannerText;
        private set => SetProperty(ref _errorBannerText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsRefreshEnabled));
            }
        }
    }

    public bool IsRefreshEnabled => !IsBusy;

    public CaptureEngineState CaptureState
    {
        get => _captureState;
        private set
        {
            if (SetProperty(ref _captureState, value))
            {
                OnPropertyChanged(nameof(IsCaptureBusy));
                OnPropertyChanged(nameof(CanStartCapture));
                OnPropertyChanged(nameof(CanStopCapture));
                OnPropertyChanged(nameof(EmptyStateMessage));
            }
        }
    }

    public string CaptureStatusBadgeText
    {
        get => _captureStatusBadgeText;
        private set => SetProperty(ref _captureStatusBadgeText, value);
    }

    public string CaptureStatusMessage
    {
        get => _captureStatusMessage;
        private set => SetProperty(ref _captureStatusMessage, value);
    }

    public bool HasCaptureError
    {
        get => _hasCaptureError;
        private set => SetProperty(ref _hasCaptureError, value);
    }

    public string CaptureErrorText
    {
        get => _captureErrorText;
        private set => SetProperty(ref _captureErrorText, value);
    }

    public bool IsCaptureBusy => CaptureState == CaptureEngineState.Starting;

    public bool NtfyForwardingEnabled
    {
        get => _ntfyForwardingEnabled;
        set
        {
            if (SetProperty(ref _ntfyForwardingEnabled, value) && _isInitialized && !_isApplyingNtfyToggle)
            {
                _ = ApplyToggleChangeAsync();
            }
        }
    }

    public int NtfyAuthModeIndex
    {
        get => _ntfyAuthModeIndex;
        set
        {
            if (SetProperty(ref _ntfyAuthModeIndex, value))
            {
                OnPropertyChanged(nameof(IsBearerAuthSelected));
                if (_isInitialized)
                {
                    RefreshAuthStatusText();
                }
            }
        }
    }

    public bool IsBearerAuthSelected => _ntfyAuthModeIndex == (int)NtfyAuthMode.BearerToken;

    public string NtfyTokenInput
    {
        get => _ntfyTokenInput;
        set => SetProperty(ref _ntfyTokenInput, value);
    }

    public bool HasStoredToken
    {
        get => _hasStoredToken;
        private set
        {
            if (SetProperty(ref _hasStoredToken, value))
            {
                OnPropertyChanged(nameof(TokenPlaceholderText));
            }
        }
    }

    public string TokenPlaceholderText => HasStoredToken
        ? "Token configured (enter new token to replace)"
        : "Enter ntfy Bearer access token";

    public string AuthStatusText
    {
        get => _authStatusText;
        private set => SetProperty(ref _authStatusText, value);
    }

    public bool IsSavingNtfySettings
    {
        get => _isSavingNtfySettings;
        private set
        {
            if (SetProperty(ref _isSavingNtfySettings, value))
            {
                OnPropertyChanged(nameof(CanSaveNtfySettings));
            }
        }
    }

    public bool CanSaveNtfySettings => !IsSavingNtfySettings;

    public string NtfyServerUrl
    {
        get => _ntfyServerUrl;
        set => SetProperty(ref _ntfyServerUrl, value);
    }

    public string NtfyTopic
    {
        get => _ntfyTopic;
        set => SetProperty(ref _ntfyTopic, value);
    }

    public string DeliveryStatusBadgeText
    {
        get => _deliveryStatusBadgeText;
        private set => SetProperty(ref _deliveryStatusBadgeText, value);
    }

    public string DeliveryStatusMessage
    {
        get => _deliveryStatusMessage;
        private set => SetProperty(ref _deliveryStatusMessage, value);
    }

    public string DeliveryStatsLabel
    {
        get => _deliveryStatsLabel;
        private set => SetProperty(ref _deliveryStatsLabel, value);
    }

    public bool IsDeliveryActive
    {
        get => _isDeliveryActive;
        private set => SetProperty(ref _isDeliveryActive, value);
    }

    public bool HasDeliveryError
    {
        get => _hasDeliveryError;
        private set => SetProperty(ref _hasDeliveryError, value);
    }

    public bool HasDeliveryFeedback
    {
        get => _hasDeliveryFeedback;
        private set => SetProperty(ref _hasDeliveryFeedback, value);
    }

    public bool IsDeliveryFeedbackError
    {
        get => _isDeliveryFeedbackError;
        private set => SetProperty(ref _isDeliveryFeedbackError, value);
    }

    public string DeliveryFeedbackText
    {
        get => _deliveryFeedbackText;
        private set => SetProperty(ref _deliveryFeedbackText, value);
    }

    public bool IsSendingTestNotification
    {
        get => _isSendingTestNotification;
        private set
        {
            if (SetProperty(ref _isSendingTestNotification, value))
            {
                OnPropertyChanged(nameof(CanSendTestNotification));
            }
        }
    }

    public bool CanSendTestNotification => !IsSendingTestNotification;

    public bool CanStartCapture =>
        CaptureState is CaptureEngineState.Stopped or CaptureEngineState.PermissionRequired or CaptureEngineState.Error;

    public bool CanStopCapture =>
        CaptureState is CaptureEngineState.Starting or CaptureEngineState.Running;

    public int NotificationCount => CapturedNotifications.Count;

    public string NotificationCountLabel
    {
        get
        {
            int count = CapturedNotifications.Count;
            return $"{count} {(count == 1 ? "notification" : "notifications")}";
        }
    }

    public bool HasNotifications => CapturedNotifications.Count > 0;
    public bool IsEmptyStateVisible => CapturedNotifications.Count == 0;
    public bool CanClearNotifications => CapturedNotifications.Count > 0;

    public string EmptyStateMessage => CaptureState switch
    {
        CaptureEngineState.Running =>
            "Listening for incoming Windows toast notifications. New notifications will appear here automatically.",
        CaptureEngineState.Starting =>
            "Starting notification capture and checking accessible Windows notifications...",
        CaptureEngineState.PermissionRequired =>
            "Grant Windows notification access above, then click Start Capture.",
        _ =>
            "Start the capture engine to retrieve accessible Windows notifications and monitor live updates."
    };

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (SetProperty(ref _startWithWindows, value) && _isInitialized && !_isUpdatingLaunchSettings)
            {
                _ = ApplyStartWithWindowsChangeAsync(value);
            }
        }
    }

    public bool StartMinimizedToTray
    {
        get => _startMinimizedToTray;
        set
        {
            if (SetProperty(ref _startMinimizedToTray, value) && _isInitialized && !_isUpdatingLaunchSettings)
            {
                SaveLaunchBehaviorSettings(showSavedFeedback: false);
            }
        }
    }

    public bool AutoStartCapture
    {
        get => _autoStartCapture;
        set
        {
            if (SetProperty(ref _autoStartCapture, value) && _isInitialized && !_isUpdatingLaunchSettings)
            {
                SaveLaunchBehaviorSettings(showSavedFeedback: false);
            }
        }
    }

    public WindowsStartupStatus StartupStatus
    {
        get => _startupStatus;
        private set => SetProperty(ref _startupStatus, value);
    }

    public string StartupStatusBadgeText
    {
        get => _startupStatusBadgeText;
        private set => SetProperty(ref _startupStatusBadgeText, value);
    }

    public string StartupStatusMessage
    {
        get => _startupStatusMessage;
        private set => SetProperty(ref _startupStatusMessage, value);
    }

    public bool CanToggleStartWithWindows
    {
        get => _canToggleStartWithWindows && !_isUpdatingStartupTask;
        private set => SetProperty(ref _canToggleStartWithWindows, value);
    }

    public bool IsUpdatingStartupTask
    {
        get => _isUpdatingStartupTask;
        private set
        {
            if (SetProperty(ref _isUpdatingStartupTask, value))
            {
                OnPropertyChanged(nameof(CanToggleStartWithWindows));
            }
        }
    }

    public bool HasLaunchFeedback
    {
        get => _hasLaunchFeedback;
        private set => SetProperty(ref _hasLaunchFeedback, value);
    }

    public UpdateState UpdateState
    {
        get => _updateState;
        private set => SetProperty(ref _updateState, value);
    }

    public string UpdateStatusBadgeText
    {
        get => _updateStatusBadgeText;
        private set => SetProperty(ref _updateStatusBadgeText, value);
    }

    public string UpdateStatusMessage
    {
        get => _updateStatusMessage;
        private set => SetProperty(ref _updateStatusMessage, value);
    }

    public string LatestAvailableVersionDisplay
    {
        get => _latestAvailableVersionDisplay;
        private set => SetProperty(ref _latestAvailableVersionDisplay, value);
    }

    public string LastUpdateCheckedDisplay
    {
        get => _lastUpdateCheckedDisplay;
        private set => SetProperty(ref _lastUpdateCheckedDisplay, value);
    }

    public string UpdateReleaseNotes
    {
        get => _updateReleaseNotes;
        private set => SetProperty(ref _updateReleaseNotes, value);
    }

    public string UpdatePublishedDateDisplay
    {
        get => _updatePublishedDateDisplay;
        private set => SetProperty(ref _updatePublishedDateDisplay, value);
    }

    public string UpdateReleaseHtmlUrl
    {
        get => _updateReleaseHtmlUrl;
        private set => SetProperty(ref _updateReleaseHtmlUrl, value);
    }

    public string UpdateReleaseKindLabel
    {
        get => _updateReleaseKindLabel;
        private set => SetProperty(ref _updateReleaseKindLabel, value);
    }

    public bool IsUpdateAvailable
    {
        get => _isUpdateAvailable;
        private set
        {
            if (SetProperty(ref _isUpdateAvailable, value))
            {
                OnPropertyChanged(nameof(CanDownloadUpdate));
                OnPropertyChanged(nameof(CanInstallUpdate));
            }
        }
    }

    public bool IsUpdateBusy
    {
        get => _isUpdateBusy;
        private set
        {
            if (SetProperty(ref _isUpdateBusy, value))
            {
                OnPropertyChanged(nameof(CanCheckForUpdates));
                OnPropertyChanged(nameof(CanDownloadUpdate));
                OnPropertyChanged(nameof(CanInstallUpdate));
            }
        }
    }

    public bool IsUpdateDownloading
    {
        get => _isUpdateDownloading;
        private set => SetProperty(ref _isUpdateDownloading, value);
    }

    public double UpdateDownloadProgress
    {
        get => _updateDownloadProgress;
        private set => SetProperty(ref _updateDownloadProgress, value);
    }

    public bool HasDownloadedUpdate
    {
        get => _hasDownloadedUpdate;
        private set
        {
            if (SetProperty(ref _hasDownloadedUpdate, value))
            {
                OnPropertyChanged(nameof(CanDownloadUpdate));
                OnPropertyChanged(nameof(CanInstallUpdate));
            }
        }
    }

    public bool HasUpdateError
    {
        get => _hasUpdateError;
        private set => SetProperty(ref _hasUpdateError, value);
    }

    public string UpdateErrorText
    {
        get => _updateErrorText;
        private set => SetProperty(ref _updateErrorText, value);
    }

    public bool ShowInAppUpdateBanner
    {
        get => _showInAppUpdateBanner;
        private set => SetProperty(ref _showInAppUpdateBanner, value);
    }

    public string InAppUpdateBannerText
    {
        get => _inAppUpdateBannerText;
        private set => SetProperty(ref _inAppUpdateBannerText, value);
    }

    public bool CanCheckForUpdates => _updateService is not null && !IsUpdateBusy;
    public bool CanDownloadUpdate => _updateService is not null && IsUpdateAvailable && !IsUpdateBusy && !HasDownloadedUpdate;
    public bool CanInstallUpdate => _updateService is not null && IsUpdateAvailable && !IsUpdateBusy;

    public bool AutoCheckForUpdates
    {
        get => _autoCheckForUpdates;
        set
        {
            if (SetProperty(ref _autoCheckForUpdates, value) && _isInitialized && !_isApplyingUpdateSettings)
            {
                PersistUpdatePreferences();
            }
        }
    }

    public bool AutoDownloadUpdates
    {
        get => _autoDownloadUpdates;
        set
        {
            if (SetProperty(ref _autoDownloadUpdates, value) && _isInitialized && !_isApplyingUpdateSettings)
            {
                PersistUpdatePreferences();
            }
        }
    }

    public bool AutoInstallUpdates
    {
        get => _autoInstallUpdates;
        set
        {
            if (SetProperty(ref _autoInstallUpdates, value) && _isInitialized && !_isApplyingUpdateSettings)
            {
                PersistUpdatePreferences();
            }
        }
    }

    public bool IncludePrereleaseUpdates
    {
        get => _includePrereleaseUpdates;
        set
        {
            if (SetProperty(ref _includePrereleaseUpdates, value) && _isInitialized && !_isApplyingUpdateSettings)
            {
                PersistUpdatePreferences();
            }
        }
    }

    public async Task CheckForUpdatesAsync()
    {
        if (_updateService is null)
        {
            return;
        }

        await _updateService.CheckForUpdatesAsync(isAutomatic: false);
    }

    public async Task DownloadUpdateAsync()
    {
        if (_updateService is null)
        {
            return;
        }

        await _updateService.DownloadUpdateAsync();
    }

    public async Task InstallUpdateAsync()
    {
        if (_updateService is null)
        {
            return;
        }

        await _updateService.InstallUpdateAsync();
    }

    public void PostponeUpdate()
    {
        _updateService?.PostponeCurrentUpdate();
    }

    public void DismissUpdateBanner()
    {
        _updateService?.DismissInAppBanner();
    }

    private void PersistUpdatePreferences()
    {
        if (_updateService is null)
        {
            return;
        }

        if (!_updateService.UpdatePreferences(
            _autoCheckForUpdates,
            _autoDownloadUpdates,
            _autoInstallUpdates,
            _includePrereleaseUpdates,
            out string? error))
        {
            HasUpdateError = true;
            UpdateErrorText = error ?? "Could not save update preferences.";
        }
    }

    private void OnUpdateStatusChanged(object? sender, UpdateStatusSnapshot snapshot)
    {
        _uiDispatcher(() => ApplyUpdateSnapshot(snapshot));
    }

    private void ApplyUpdateSnapshot(UpdateStatusSnapshot snapshot)
    {
        UpdateState = snapshot.State;
        UpdateStatusBadgeText = snapshot.StatusBadgeText;
        UpdateStatusMessage = snapshot.StatusMessage;
        LatestAvailableVersionDisplay = !string.IsNullOrWhiteSpace(snapshot.LatestVersion)
            ? snapshot.LatestVersion
            : AppVersion;
        LastUpdateCheckedDisplay = snapshot.LastCheckedUtc.HasValue
            ? snapshot.LastCheckedUtc.Value.ToLocalTime().ToString("g")
            : "Never";

        IsUpdateBusy = snapshot.State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing;
        IsUpdateDownloading = snapshot.State == UpdateState.Downloading;
        UpdateDownloadProgress = snapshot.DownloadProgressPercent;
        HasDownloadedUpdate = !string.IsNullOrWhiteSpace(snapshot.DownloadedPackagePath)
            && File.Exists(snapshot.DownloadedPackagePath);
        HasUpdateError = !string.IsNullOrWhiteSpace(snapshot.ErrorMessage);
        UpdateErrorText = snapshot.ErrorMessage ?? string.Empty;

        GitHubReleaseInfo? rel = snapshot.AvailableRelease;
        IsUpdateAvailable = rel is not null;
        if (rel is not null)
        {
            UpdateReleaseNotes = rel.ReleaseNotes;
            UpdatePublishedDateDisplay = rel.PublishedAtUtc.HasValue
                ? $"Published {rel.PublishedAtUtc.Value.ToLocalTime():MMM d, yyyy}"
                : string.Empty;
            UpdateReleaseHtmlUrl = rel.HtmlUrl;
            UpdateReleaseKindLabel = rel.IsMandatory
                ? "Mandatory update"
                : rel.IsPrerelease ? "Beta / Prerelease" : "Optional update";
            InAppUpdateBannerText = snapshot.State == UpdateState.ReadyToInstall
                ? $"Synora {rel.TagName} has been downloaded and verified. Open Settings to install."
                : $"Synora {rel.TagName} is available. Open Settings to view release notes and update.";
        }
        else
        {
            UpdateReleaseNotes = string.Empty;
            UpdatePublishedDateDisplay = string.Empty;
            UpdateReleaseKindLabel = string.Empty;
            InAppUpdateBannerText = string.Empty;
        }

        ShowInAppUpdateBanner = snapshot.ShowInAppBanner;
    }

    public bool IsLaunchFeedbackError
    {
        get => _isLaunchFeedbackError;
        private set => SetProperty(ref _isLaunchFeedbackError, value);
    }

    public string LaunchFeedbackText
    {
        get => _launchFeedbackText;
        private set => SetProperty(ref _launchFeedbackText, value);
    }

    public void SetUiDispatcher(Action<Action> dispatcher)
    {
        _uiDispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    public async Task InitializeAsync(
        NtfySettings? preloadedSettings = null,
        LaunchBehaviorSettings? preloadedLaunchSettings = null)
    {
        _logger.Info("ViewModel", "Initializing MainViewModel and checking initial permission state.");
        NotificationAccessSnapshot snapshot = _permissionService.CheckAccessStatus();
        ApplySnapshot(snapshot);
        ApplyCaptureSnapshot(new CaptureStatusSnapshot(
            _captureService.CurrentState,
            _captureService.CurrentStatusMessage,
            _captureService.CurrentErrorMessage));

        NtfySettings savedSettings = preloadedSettings ?? _settingsStore.Load();
        _ntfyForwardingEnabled = savedSettings.IsForwardingEnabled;
        OnPropertyChanged(nameof(NtfyForwardingEnabled));
        NtfyServerUrl = savedSettings.ServerUrl;
        NtfyTopic = savedSettings.Topic;
        _ntfyAuthModeIndex = (int)savedSettings.AuthMode;
        OnPropertyChanged(nameof(NtfyAuthModeIndex));
        OnPropertyChanged(nameof(IsBearerAuthSelected));

        CredentialLoadResult credResult = await _credentialStore.LoadTokenAsync();
        if (credResult.Success && credResult.Exists && credResult.Token is not null)
        {
            _inMemoryToken = credResult.Token;
            HasStoredToken = true;
        }
        else
        {
            _inMemoryToken = null;
            HasStoredToken = false;
        }

        NtfySettings reconciled = savedSettings with { HasStoredToken = HasStoredToken };
        if (!credResult.Success && savedSettings.AuthMode == NtfyAuthMode.BearerToken)
        {
            if (reconciled.IsForwardingEnabled)
            {
                reconciled = reconciled with { IsForwardingEnabled = false };
                _ntfyForwardingEnabled = false;
                OnPropertyChanged(nameof(NtfyForwardingEnabled));
            }

            AuthStatusText = credResult.ErrorMessage ?? "Stored token could not be decrypted.";
            HasDeliveryFeedback = true;
            IsDeliveryFeedbackError = true;
            DeliveryFeedbackText = AuthStatusText;
        }
        else
        {
            RefreshAuthStatusText();
        }

        _forwardingCoordinator.UpdateSettings(reconciled, _inMemoryToken);
        ApplyDeliverySnapshot(_forwardingCoordinator.GetStatusSnapshot());
        ApplyFilterSnapshot(_filteringService.GetSnapshot());

        _relaySettings = _relaySettingsStore.Load();
        CredentialLoadResult relayCred = await _relayCredentialStore.LoadTokenAsync();
        if (relayCred.Success && relayCred.Exists && relayCred.Token is not null)
        {
            _inMemoryRelayToken = relayCred.Token;
            _relaySettings = _relaySettings with { HasStoredToken = true };
        }
        else
        {
            _inMemoryRelayToken = null;
            _relaySettings = _relaySettings with { HasStoredToken = false };
        }

        ApplyRelaySettingsSnapshot(_relaySettings);

        LaunchBehaviorSettings launchSettings = preloadedLaunchSettings ?? _launchSettingsStore.Load();
        WindowsStartupSnapshot startupSnapshot = await _windowsStartupService.GetStatusAsync();

        _isUpdatingLaunchSettings = true;
        try
        {
            _startMinimizedToTray = launchSettings.StartMinimizedToTray;
            OnPropertyChanged(nameof(StartMinimizedToTray));

            _autoStartCapture = launchSettings.AutoStartCapture;
            OnPropertyChanged(nameof(AutoStartCapture));

            ApplyStartupSnapshot(startupSnapshot);

            if (launchSettings.StartWithWindows != startupSnapshot.IsEnabled
                && startupSnapshot.Status is not (WindowsStartupStatus.Unavailable or WindowsStartupStatus.Error))
            {
                LaunchBehaviorSettings reconciledLaunch = launchSettings with { StartWithWindows = startupSnapshot.IsEnabled };
                _launchSettingsStore.Save(reconciledLaunch, out _);
            }
        }
        finally
        {
            _isUpdatingLaunchSettings = false;
        }

        if (_updateService is not null)
        {
            UpdateSettings updateSettings = _updateService.GetSettings();
            _isApplyingUpdateSettings = true;
            try
            {
                _autoCheckForUpdates = updateSettings.AutoCheckForUpdates;
                OnPropertyChanged(nameof(AutoCheckForUpdates));
                _autoDownloadUpdates = updateSettings.AutoDownloadUpdates;
                OnPropertyChanged(nameof(AutoDownloadUpdates));
                _autoInstallUpdates = updateSettings.AutoInstallUpdates;
                OnPropertyChanged(nameof(AutoInstallUpdates));
                _includePrereleaseUpdates = updateSettings.IncludePrereleases;
                OnPropertyChanged(nameof(IncludePrereleaseUpdates));
            }
            finally
            {
                _isApplyingUpdateSettings = false;
            }

            ApplyUpdateSnapshot(_updateService.GetStatusSnapshot());
            OnPropertyChanged(nameof(CanCheckForUpdates));
        }

        _isInitialized = true;

        if (_updateService is not null)
        {
            _ = _updateService.RunStartupCheckIfEnabledAsync();
        }

        if (LaunchBehaviorPolicy.ShouldAutoStartCapture(launchSettings, _captureService.CurrentState))
        {
            _logger.Info("ViewModel", "Auto-start capture is enabled; starting notification capture during initialization.");
            try
            {
                await StartCaptureAsync();
            }
            catch (Exception ex)
            {
                _logger.Error("ViewModel", "Unexpected error while auto-starting notification capture.", ex);
            }
        }
    }

    private async Task ApplyStartWithWindowsChangeAsync(bool desiredEnabled)
    {
        if (IsUpdatingStartupTask)
        {
            return;
        }

        IsUpdatingStartupTask = true;
        _isUpdatingLaunchSettings = true;
        try
        {
            WindowsStartupSnapshot result = await _windowsStartupService.SetEnabledAsync(desiredEnabled);
            ApplyStartupSnapshot(result);

            if (!string.IsNullOrWhiteSpace(result.FeedbackMessage))
            {
                ShowLaunchFeedback(result.IsFeedbackError, result.FeedbackMessage);
            }

            SaveLaunchBehaviorSettings(showSavedFeedback: false);
        }
        finally
        {
            _isUpdatingLaunchSettings = false;
            IsUpdatingStartupTask = false;
        }
    }

    private void ApplyStartupSnapshot(WindowsStartupSnapshot snapshot)
    {
        StartupStatus = snapshot.Status;
        StartupStatusBadgeText = snapshot.BadgeText;
        StartupStatusMessage = snapshot.Message;
        _canToggleStartWithWindows = snapshot.CanToggle;
        OnPropertyChanged(nameof(CanToggleStartWithWindows));

        _startWithWindows = snapshot.IsEnabled;
        OnPropertyChanged(nameof(StartWithWindows));
    }

    private void SaveLaunchBehaviorSettings(bool showSavedFeedback)
    {
        var settings = new LaunchBehaviorSettings(
            StartWithWindows: _startWithWindows,
            StartMinimizedToTray: _startMinimizedToTray,
            AutoStartCapture: _autoStartCapture);

        if (!_launchSettingsStore.Save(settings, out string? error))
        {
            ShowLaunchFeedback(isError: true, error ?? "Could not save launch behavior settings.");
            return;
        }

        if (showSavedFeedback)
        {
            ShowLaunchFeedback(isError: false, "Launch behavior settings saved.");
        }
    }

    private void ShowLaunchFeedback(bool isError, string message)
    {
        HasLaunchFeedback = true;
        IsLaunchFeedbackError = isError;
        LaunchFeedbackText = message;
    }

    public async Task RequestAccessAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        IsPrimaryActionEnabled = false;
        ApplicationStatus = "Requesting notification access...";

        try
        {
            NotificationAccessSnapshot snapshot = await _permissionService.RequestAccessAsync();
            ApplySnapshot(snapshot);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void RefreshAccess()
    {
        if (IsBusy)
        {
            return;
        }

        _logger.Info("ViewModel", "User triggered permission status refresh.");
        NotificationAccessSnapshot snapshot = _permissionService.CheckAccessStatus();
        ApplySnapshot(snapshot);
    }

    public async Task OpenPermissionSettingsAsync()
    {
        bool opened = await _permissionService.OpenNotificationSettingsAsync();
        if (!opened)
        {
            HasError = true;
            ErrorBannerText = "Could not open Windows Notification Settings automatically. Open Settings > Privacy & security > Notifications manually.";
        }
    }

    public async Task StartCaptureAsync()
    {
        _logger.Info("ViewModel", "User requested capture start.");
        bool started = await _captureService.StartAsync();

        // Keep the permission card synchronized in case access state changed externally.
        if (!started)
        {
            NotificationAccessSnapshot snapshot = _permissionService.CheckAccessStatus();
            ApplySnapshot(snapshot);
        }
    }

    public void StopCapture()
    {
        _logger.Info("ViewModel", "User requested capture stop.");
        _captureService.Stop();
    }

    public void ClearNotifications()
    {
        int count = CapturedNotifications.Count;
        CapturedNotifications.Clear();
        _captureService.ClearDeduplicationCache();
        NotifyCollectionStateChanged();

        _logger.Info("ViewModel", $"Cleared {count} in-memory UI notification(s); Windows notification history unchanged.");
    }

    private async Task ApplyToggleChangeAsync()
    {
        _isApplyingNtfyToggle = true;
        try
        {
            await SaveNtfySettingsAsync();
        }
        finally
        {
            _isApplyingNtfyToggle = false;
        }
    }

    public async Task SaveNtfySettingsAsync()
    {
        if (IsSavingNtfySettings)
        {
            return;
        }

        IsSavingNtfySettings = true;
        try
        {
            NtfyAuthMode targetAuthMode = IsBearerAuthSelected ? NtfyAuthMode.BearerToken : NtfyAuthMode.None;
            bool hasNewTokenInput = !string.IsNullOrWhiteSpace(NtfyTokenInput);
            string? nextTokenInMemory = _inMemoryToken;
            bool nextHasStoredToken = HasStoredToken;

            if (targetAuthMode == NtfyAuthMode.BearerToken)
            {
                if (hasNewTokenInput)
                {
                    if (!NtfySettings.TryValidateToken(NtfyTokenInput, out _, out string? tokenValidationError))
                    {
                        RevertForwardingToggleIfEnabled();
                        ShowDeliveryFeedback(isError: true, tokenValidationError ?? "Invalid Bearer access token.");
                        return;
                    }
                }
                else if (!HasStoredToken || string.IsNullOrWhiteSpace(_inMemoryToken))
                {
                    if (NtfyForwardingEnabled)
                    {
                        RevertForwardingToggleIfEnabled();
                        ShowDeliveryFeedback(isError: true, "Enter and save a Bearer access token before enabling forwarding.");
                        return;
                    }
                }
            }

            if (!NtfySettings.TryNormalizeAndValidate(
                NtfyForwardingEnabled,
                NtfyServerUrl,
                NtfyTopic,
                requireTopic: NtfyForwardingEnabled,
                out NtfySettings normalized,
                out string? validationError,
                targetAuthMode,
                hasStoredToken: targetAuthMode == NtfyAuthMode.BearerToken && (hasNewTokenInput || HasStoredToken)))
            {
                RevertForwardingToggleIfEnabled();
                ShowDeliveryFeedback(isError: true, validationError ?? "Invalid ntfy settings.");
                return;
            }

            string? authFeedbackSuffix = null;

            if (targetAuthMode == NtfyAuthMode.None)
            {
                bool hadToken = HasStoredToken || _credentialStore.HasStoredCredentialFile();
                if (!_credentialStore.RemoveToken(out string? removeErr))
                {
                    ShowDeliveryFeedback(isError: true, removeErr ?? "Could not remove stored token.");
                    return;
                }

                nextTokenInMemory = null;
                nextHasStoredToken = false;
                NtfyTokenInput = string.Empty;
                if (hadToken)
                {
                    authFeedbackSuffix = " Stored token removed.";
                }
            }
            else if (hasNewTokenInput)
            {
                (bool savedToken, string? tokenSaveErr) = await _credentialStore.SaveTokenAsync(NtfyTokenInput);
                if (!savedToken)
                {
                    RevertForwardingToggleIfEnabled();
                    ShowDeliveryFeedback(isError: true, tokenSaveErr ?? "Could not save ntfy access token.");
                    return;
                }

                NtfySettings.TryValidateToken(NtfyTokenInput, out string validatedToken, out _);
                nextTokenInMemory = validatedToken;
                nextHasStoredToken = true;
                NtfyTokenInput = string.Empty;
                authFeedbackSuffix = " Access token encrypted and saved.";
            }

            NtfySettings finalSettings = normalized with { HasStoredToken = nextHasStoredToken };

            if (!_settingsStore.Save(finalSettings, out string? saveError))
            {
                ShowDeliveryFeedback(isError: true, saveError ?? "Failed to save ntfy settings.");
                return;
            }

            _inMemoryToken = nextTokenInMemory;
            HasStoredToken = nextHasStoredToken;

            _isApplyingNtfyToggle = true;
            try
            {
                _ntfyForwardingEnabled = finalSettings.IsForwardingEnabled;
                OnPropertyChanged(nameof(NtfyForwardingEnabled));
            }
            finally
            {
                _isApplyingNtfyToggle = false;
            }

            NtfyServerUrl = finalSettings.ServerUrl;
            NtfyTopic = finalSettings.Topic;
            _forwardingCoordinator.UpdateSettings(finalSettings, _inMemoryToken);

            if (targetAuthMode == NtfyAuthMode.BearerToken && hasNewTokenInput)
            {
                AuthStatusText = "Token saved securely (Windows DPAPI).";
            }
            else
            {
                RefreshAuthStatusText();
            }

            string baseMsg = finalSettings.IsForwardingEnabled
                ? "Configuration saved. Live Windows notifications will be forwarded via ntfy."
                : "Configuration saved. Outbound ntfy forwarding is disabled.";
            ShowDeliveryFeedback(isError: false, baseMsg + (authFeedbackSuffix ?? string.Empty));
        }
        finally
        {
            IsSavingNtfySettings = false;
        }
    }

    public void RemoveNtfyToken()
    {
        if (!_credentialStore.RemoveToken(out string? removeError))
        {
            ShowDeliveryFeedback(isError: true, removeError ?? "Could not remove stored token.");
            return;
        }

        _inMemoryToken = null;
        NtfyTokenInput = string.Empty;
        HasStoredToken = false;

        NtfyAuthMode currentMode = IsBearerAuthSelected ? NtfyAuthMode.BearerToken : NtfyAuthMode.None;
        bool nextForwarding = currentMode == NtfyAuthMode.BearerToken ? false : NtfyForwardingEnabled;

        if (_ntfyForwardingEnabled != nextForwarding)
        {
            _isApplyingNtfyToggle = true;
            try
            {
                _ntfyForwardingEnabled = nextForwarding;
                OnPropertyChanged(nameof(NtfyForwardingEnabled));
            }
            finally
            {
                _isApplyingNtfyToggle = false;
            }
        }

        if (NtfySettings.TryNormalizeAndValidate(
            nextForwarding,
            NtfyServerUrl,
            NtfyTopic,
            requireTopic: false,
            out NtfySettings updated,
            out _,
            currentMode,
            hasStoredToken: false))
        {
            _settingsStore.Save(updated, out _);
            _forwardingCoordinator.UpdateSettings(updated, null);
        }

        AuthStatusText = "Token removed. No credential stored.";
        ShowDeliveryFeedback(isError: false, "Stored ntfy access token removed.");
    }

    public async Task SendTestNotificationAsync()
    {
        if (IsSendingTestNotification)
        {
            return;
        }

        NtfyAuthMode targetAuthMode = IsBearerAuthSelected ? NtfyAuthMode.BearerToken : NtfyAuthMode.None;
        string? tokenToTest = null;

        if (targetAuthMode == NtfyAuthMode.BearerToken)
        {
            if (!string.IsNullOrWhiteSpace(NtfyTokenInput))
            {
                if (!NtfySettings.TryValidateToken(NtfyTokenInput, out string validTyped, out string? tokenErr))
                {
                    ShowDeliveryFeedback(isError: true, tokenErr ?? "Invalid Bearer access token.");
                    return;
                }

                tokenToTest = validTyped;
            }
            else if (HasStoredToken && !string.IsNullOrWhiteSpace(_inMemoryToken))
            {
                tokenToTest = _inMemoryToken;
            }
            else
            {
                ShowDeliveryFeedback(isError: true, "Enter or save a Bearer access token before testing.");
                return;
            }
        }

        if (!NtfySettings.TryNormalizeAndValidate(
            NtfyForwardingEnabled,
            NtfyServerUrl,
            NtfyTopic,
            requireTopic: true,
            out NtfySettings candidate,
            out string? validationError,
            targetAuthMode,
            hasStoredToken: tokenToTest is not null))
        {
            ShowDeliveryFeedback(isError: true, validationError ?? "Enter a valid ntfy server URL and topic before sending a test notification.");
            return;
        }

        IsSendingTestNotification = true;
        HasDeliveryFeedback = false;
        DeliveryFeedbackText = string.Empty;

        try
        {
            NtfyDeliveryResult result = await _forwardingCoordinator.SendTestNotificationAsync(candidate, tokenToTest);
            ShowDeliveryFeedback(
                isError: !result.Success,
                result.Success
                    ? "Test notification sent! Check your subscribed ntfy client."
                    : result.Message);
        }
        finally
        {
            IsSendingTestNotification = false;
        }
    }

    public void Shutdown()
    {
        StopPairingPolling();
        _inMemoryToken = null;
        _inMemoryRelayToken = null;
        NtfyTokenInput = string.Empty;
        _captureService.StatusChanged -= OnCaptureStatusChanged;
        _captureService.NotificationCaptured -= OnNotificationCaptured;
        _captureService.NotificationUpdated -= OnNotificationUpdated;
        _captureService.NotificationRemoved -= OnNotificationRemoved;
        _forwardingCoordinator.DeliveryStatusChanged -= OnDeliveryStatusChanged;
        _filteringService.SettingsChanged -= OnFilterSettingsChanged;
        if (_updateService is not null)
        {
            _updateService.StatusChanged -= OnUpdateStatusChanged;
            _updateService.Dispose();
        }
        _forwardingCoordinator.Dispose();
        _captureService.Dispose();
        _relayDeliveryService.Dispose();
    }

    private void RevertForwardingToggleIfEnabled()
    {
        if (_ntfyForwardingEnabled)
        {
            _isApplyingNtfyToggle = true;
            try
            {
                _ntfyForwardingEnabled = false;
                OnPropertyChanged(nameof(NtfyForwardingEnabled));
            }
            finally
            {
                _isApplyingNtfyToggle = false;
            }
        }
    }

    private void ShowDeliveryFeedback(bool isError, string message)
    {
        HasDeliveryFeedback = true;
        IsDeliveryFeedbackError = isError;
        DeliveryFeedbackText = message;
    }

    private void RefreshAuthStatusText()
    {
        if (!IsBearerAuthSelected)
        {
            AuthStatusText = "Authentication disabled (public / open topic mode).";
            return;
        }

        AuthStatusText = HasStoredToken
            ? "Token configured (protected with Windows DPAPI)."
            : "Bearer Token selected — enter and save an access token.";
    }

    private void OnDeliveryStatusChanged(object? sender, DeliveryStatusSnapshot snapshot)
    {
        _uiDispatcher(() => ApplyDeliverySnapshot(snapshot));
    }

    private void ApplyDeliverySnapshot(DeliveryStatusSnapshot snapshot)
    {
        DeliveryStatusBadgeText = snapshot.StatusBadgeText;
        DeliveryStatusMessage = snapshot.StatusMessage;
        DeliveryStatsLabel = $"Forwarded: {snapshot.ForwardedCount}  •  Failed: {snapshot.FailedCount}";
        IsDeliveryActive = snapshot.IsForwardingEnabled && snapshot.IsConfigured && !snapshot.HasError;
        HasDeliveryError = snapshot.HasError;
    }

    private void OnCaptureStatusChanged(object? sender, CaptureStatusSnapshot snapshot)
    {
        _uiDispatcher(() => ApplyCaptureSnapshot(snapshot));
    }

    private void OnNotificationCaptured(object? sender, CapturedNotification notification)
    {
        _uiDispatcher(() =>
        {
            int existingIndex = FindExistingIndex(notification);
            if (existingIndex >= 0)
            {
                CapturedNotifications[existingIndex] = notification;
            }
            else
            {
                CapturedNotifications.Insert(0, notification);
                NotifyCollectionStateChanged();
            }
        });
    }

    private void OnNotificationUpdated(object? sender, CapturedNotification notification)
    {
        _uiDispatcher(() =>
        {
            int existingIndex = FindExistingIndex(notification);
            if (existingIndex >= 0)
            {
                CapturedNotifications[existingIndex] = notification;
            }
            else
            {
                CapturedNotifications.Insert(0, notification);
                NotifyCollectionStateChanged();
            }
        });
    }

    private void OnNotificationRemoved(object? sender, uint notificationId)
    {
        _uiDispatcher(() =>
        {
            for (int i = CapturedNotifications.Count - 1; i >= 0; i--)
            {
                if (CapturedNotifications[i].NotificationId == notificationId)
                {
                    CapturedNotifications.RemoveAt(i);
                    NotifyCollectionStateChanged();
                    break;
                }
            }
        });
    }

    private int FindExistingIndex(CapturedNotification notification)
    {
        for (int i = 0; i < CapturedNotifications.Count; i++)
        {
            CapturedNotification existing = CapturedNotifications[i];
            if (notification.NotificationId != 0 && existing.NotificationId == notification.NotificationId)
            {
                return i;
            }

            if (string.Equals(existing.DeduplicationKey, notification.DeduplicationKey, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private void NotifyCollectionStateChanged()
    {
        OnPropertyChanged(nameof(NotificationCount));
        OnPropertyChanged(nameof(NotificationCountLabel));
        OnPropertyChanged(nameof(HasNotifications));
        OnPropertyChanged(nameof(IsEmptyStateVisible));
        OnPropertyChanged(nameof(CanClearNotifications));
    }

    private void ApplyCaptureSnapshot(CaptureStatusSnapshot snapshot)
    {
        CaptureState = snapshot.State;
        CaptureStatusMessage = snapshot.StatusMessage;
        HasCaptureError = !string.IsNullOrWhiteSpace(snapshot.ErrorMessage);
        CaptureErrorText = snapshot.ErrorMessage ?? string.Empty;

        CaptureStatusBadgeText = snapshot.State switch
        {
            CaptureEngineState.Stopped => "Stopped",
            CaptureEngineState.Starting => "Starting...",
            CaptureEngineState.Running => "Running",
            CaptureEngineState.PermissionRequired => "Permission Required",
            CaptureEngineState.Error => "Error",
            _ => snapshot.State.ToString()
        };

        if (snapshot.State == CaptureEngineState.Running)
        {
            ApplicationStatus = "Capture engine running — monitoring Windows notifications";
        }
        else if (snapshot.State == CaptureEngineState.Stopped && AccessState == NotificationAccessState.AccessGranted)
        {
            ApplicationStatus = "Ready — permission granted (capture stopped)";
        }
    }

    private void ApplySnapshot(NotificationAccessSnapshot snapshot)
    {
        AccessState = snapshot.State;
        StatusHeadline = snapshot.Headline;
        StatusExplanation = snapshot.Explanation;
        RawApiStatus = snapshot.RawApiStatus;
        LastCheckedDisplay = snapshot.CheckedAt.ToString("HH:mm:ss");
        HasError = !string.IsNullOrWhiteSpace(snapshot.ErrorMessage);
        ErrorBannerText = snapshot.ErrorMessage ?? string.Empty;

        switch (snapshot.State)
        {
            case NotificationAccessState.NotRequested:
                StatusBadgeText = "Not Requested";
                PrimaryActionText = "Grant Notification Access";
                IsPrimaryActionEnabled = true;
                ShowOpenSettingsButton = false;
                ApplicationStatus = "Ready — awaiting notification access";
                break;

            case NotificationAccessState.AccessGranted:
                StatusBadgeText = "Access Granted";
                PrimaryActionText = "Access Granted";
                IsPrimaryActionEnabled = false;
                ShowOpenSettingsButton = true;
                ApplicationStatus = CaptureState == CaptureEngineState.Running
                    ? "Capture engine running — monitoring Windows notifications"
                    : "Ready — permission granted (capture stopped)";
                break;

            case NotificationAccessState.AccessDenied:
                StatusBadgeText = "Access Denied";
                PrimaryActionText = "Open Permission Settings";
                IsPrimaryActionEnabled = true;
                ShowOpenSettingsButton = true;
                ApplicationStatus = "Action required — enable access in Windows Settings";
                break;

            case NotificationAccessState.AccessUnavailable:
                StatusBadgeText = "Access Unavailable";
                PrimaryActionText = "Recheck Availability";
                IsPrimaryActionEnabled = true;
                ShowOpenSettingsButton = snapshot.HasPackageIdentity;
                ApplicationStatus = snapshot.HasPackageIdentity
                    ? "Unavailable — API not supported in current session"
                    : "Limited — launch via MSIX package for listener access";
                break;

            case NotificationAccessState.Error:
                StatusBadgeText = "Error";
                PrimaryActionText = "Retry Permission Check";
                IsPrimaryActionEnabled = true;
                ShowOpenSettingsButton = snapshot.HasPackageIdentity;
                ApplicationStatus = "Attention — permission check encountered an error";
                break;
        }
    }

    private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
