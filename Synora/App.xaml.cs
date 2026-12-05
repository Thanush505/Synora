using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Synora.Configuration;
using Synora.Logging;
using Synora.Services;
using Synora.ViewModels;
using Synora.Views;

namespace Synora;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceKey = "Synora.MainInstance";

    private readonly AppLogger _logger;
    private AppInstance? _mainInstance;
    private MainViewModel? _viewModel;
    private MainWindow? _mainWindow;
    private SystemTrayService? _trayService;
    private TrayStatusCoordinator? _trayStatusCoordinator;
    private bool _isExiting;
    private bool _isShutdownComplete;

    public App()
    {
        InitializeComponent();

        _logger = new AppLogger();
        UnhandledException += OnUnhandledException;

        _logger.Info("Startup", $"{AppMetadata.AppName} starting. Version={AppMetadata.GetDisplayVersion()}, " +
                                $"OS={Environment.OSVersion}, Arch={RuntimeInformation.ProcessArchitecture}, " +
                                $"HasPackageIdentity={AppMetadata.HasPackageIdentity()}, " +
                                $"PackageFamily={AppMetadata.GetPackageFamilyName()}");
    }

    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        try
        {
            if (_mainWindow is not null)
            {
                _logger.Info("Lifecycle", "OnLaunched invoked while MainWindow already exists; restoring existing window.");
                _mainWindow.ShowAndBringToFront();
                return;
            }

            try
            {
                AppInstance mainInstance = AppInstance.FindOrRegisterForKey(SingleInstanceKey);
                if (!mainInstance.IsCurrent)
                {
                    _logger.Info("Lifecycle", "Existing Synora instance detected; redirecting activation to primary instance and exiting secondary instance.");
                    AppActivationArguments activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
                    await mainInstance.RedirectActivationToAsync(activationArgs);
                    Exit();
                    return;
                }

                _mainInstance = mainInstance;
                _mainInstance.Activated += OnAppInstanceActivated;
            }
            catch (Exception ex)
            {
                _logger.Warning("Lifecycle", $"Single-instance registration unavailable in this runtime context: {ex.Message}");
            }

            var permissionService = new NotificationPermissionService(_logger);
            var captureService = new NotificationCaptureService(permissionService, _logger);
            var settingsStore = new NtfySettingsStore(_logger);
            var credentialStore = new NtfyCredentialStore(_logger);
            NtfySettings initialSettings = settingsStore.Load();
            var launchSettingsStore = new LaunchBehaviorSettingsStore(_logger);
            LaunchBehaviorSettings initialLaunchSettings = launchSettingsStore.Load();
            var windowsStartupService = new WindowsStartupService(_logger);
            var filterSettingsStore = new NotificationFilterSettingsStore(_logger);
            var filteringService = new NotificationFilteringService(filterSettingsStore, _logger);
            var relaySettingsStore = new RelaySettingsStore(_logger);
            var relayCredentialStore = new RelayCredentialStore(_logger);
            var relayDeliveryService = new RelayDeliveryService(_logger);
            var forwardingPolicy = new ForwardingPolicy();
            var deliveryService = new NtfyDeliveryService(_logger);
            var relayTarget = new RelayDeliveryTarget(
                relayDeliveryService,
                () => _viewModel is not null
                    ? _viewModel.GetCurrentRelayState()
                    : (RelaySettings.Default, null));
            var forwardingCoordinator = new NotificationForwardingCoordinator(
                captureService,
                forwardingPolicy,
                deliveryService,
                initialSettings,
                _logger,
                initialBearerToken: null,
                filteringService: filteringService,
                relayTarget: relayTarget);
            var updateSettingsStore = new UpdateSettingsStore(_logger);
            var releaseClient = new GitHubReleaseClient(_logger);
            var packageVerifier = new UpdatePackageVerifier();
            var appInstallerLauncher = new WindowsAppInstallerLauncher(_logger);
            var updateService = new AppUpdateService(
                updateSettingsStore,
                releaseClient,
                packageVerifier,
                appInstallerLauncher,
                _logger);

            _viewModel = new MainViewModel(
                permissionService,
                captureService,
                settingsStore,
                credentialStore,
                forwardingCoordinator,
                launchSettingsStore,
                windowsStartupService,
                filteringService,
                relaySettingsStore,
                relayCredentialStore,
                relayDeliveryService,
                _logger,
                updateService);

            _mainWindow = new MainWindow(_viewModel, _logger);

            _trayService = new SystemTrayService(_logger);
            _trayService.SetDispatcher(action =>
            {
                if (_mainWindow is null)
                {
                    return;
                }

                if (_mainWindow.DispatcherQueue.HasThreadAccess)
                {
                    action();
                }
                else
                {
                    _mainWindow.DispatcherQueue.TryEnqueue(() => action());
                }
            });
            _trayService.ShowRequested += OnTrayShowRequested;
            _trayService.ExitRequested += OnTrayExitRequested;
            bool trayInitialized = _trayService.Initialize();
            if (!trayInitialized)
            {
                _logger.Warning("Lifecycle", "System tray initialization failed; window close will exit Synora normally.");
            }

            _trayStatusCoordinator = new TrayStatusCoordinator(
                captureService,
                forwardingCoordinator,
                _trayService,
                _logger);

            _mainWindow.CanHideToTray = () => !_isExiting && (_trayService?.IsInitialized ?? false);
            _mainWindow.Closed += OnMainWindowClosed;

            bool isStartupTaskLaunch = IsStartupTaskActivation();
            bool launchHidden = LaunchBehaviorPolicy.ShouldLaunchHiddenToTray(initialLaunchSettings, trayInitialized);
            if (launchHidden)
            {
                _mainWindow.MarkHiddenToTrayOnLaunch();
                _logger.Info("Lifecycle", $"Synora launched minimized to tray. StartupTaskLaunch={isStartupTaskLaunch}, SystemTrayInitialized={trayInitialized}.");
            }
            else
            {
                if (initialLaunchSettings.StartMinimizedToTray && !trayInitialized)
                {
                    _logger.Warning("Lifecycle", "Start minimized to tray is enabled, but system tray initialization failed; showing MainWindow as safe fallback.");
                }

                _mainWindow.Activate();
                _logger.Info("Lifecycle", $"MainWindow activated. StartupTaskLaunch={isStartupTaskLaunch}, SystemTrayInitialized={trayInitialized}.");
            }

            await _viewModel.InitializeAsync(initialSettings, initialLaunchSettings);
            _trayStatusCoordinator?.Refresh();
        }
        catch (Exception ex)
        {
            _logger.Error("Lifecycle", "Fatal error during OnLaunched.", ex);
            ShutdownServices();
            throw;
        }
    }

    private void OnAppInstanceActivated(object? sender, AppActivationArguments e)
    {
        _logger.Info("Lifecycle", "Secondary launch redirected to primary instance; restoring MainWindow.");
        OnTrayShowRequested(this, EventArgs.Empty);
    }

    private void OnTrayShowRequested(object? sender, EventArgs e)
    {
        if (_mainWindow is null || _isExiting)
        {
            return;
        }

        if (_mainWindow.DispatcherQueue.HasThreadAccess)
        {
            _mainWindow.ShowAndBringToFront();
        }
        else
        {
            _mainWindow.DispatcherQueue.TryEnqueue(() => _mainWindow?.ShowAndBringToFront());
        }
    }

    private void OnTrayExitRequested(object? sender, EventArgs e)
    {
        ExitApplication();
    }

    private void ExitApplication()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        _logger.Info("Lifecycle", "Explicit exit requested from system tray. Stopping capture, disposing forwarding services, and removing tray icon.");

        ShutdownServices();

        if (_mainWindow is not null)
        {
            _mainWindow.PrepareForExit();
            _mainWindow.Close();
        }

        Exit();
    }

    private void OnMainWindowClosed(object sender, WindowEventArgs args)
    {
        ShutdownServices();
        _logger.Info("Lifecycle", $"{AppMetadata.AppName} main window closed. Shutdown complete.");
    }

    private void ShutdownServices()
    {
        if (_isShutdownComplete)
        {
            return;
        }

        _isShutdownComplete = true;

        if (_mainInstance is not null)
        {
            _mainInstance.Activated -= OnAppInstanceActivated;
            _mainInstance = null;
        }

        if (_trayStatusCoordinator is not null)
        {
            _trayStatusCoordinator.Dispose();
            _trayStatusCoordinator = null;
        }

        if (_trayService is not null)
        {
            _trayService.ShowRequested -= OnTrayShowRequested;
            _trayService.ExitRequested -= OnTrayExitRequested;
            _trayService.Dispose();
            _trayService = null;
        }

        _viewModel?.Shutdown();
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        _logger.Error("UnhandledException", $"Unhandled UI exception: {e.Message}", e.Exception);
    }

    private static bool IsStartupTaskActivation()
    {
        try
        {
            return AppInstance.GetCurrent().GetActivatedEventArgs().Kind == ExtendedActivationKind.StartupTask;
        }
        catch
        {
            return false;
        }
    }
}
