using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Synora.Configuration;
using Synora.Logging;
using Synora.Models;
using Synora.Services;
using Synora.ViewModels;
using Windows.Graphics;
using Windows.Storage.Streams;
using Windows.UI;
using WinRT.Interop;

namespace Synora.Views;

/// <summary>
/// Primary foundation window displaying Synora identity, permission workflow, and live notification capture.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly AppLogger _logger;
    private bool _allowClose;

    private static readonly SolidColorBrush GrantedBrush = new(Color.FromArgb(255, 52, 211, 153));
    private static readonly SolidColorBrush GrantedBgBrush = new(Color.FromArgb(36, 52, 211, 153));
    private static readonly SolidColorBrush DeniedBrush = new(Color.FromArgb(255, 248, 113, 113));
    private static readonly SolidColorBrush DeniedBgBrush = new(Color.FromArgb(36, 248, 113, 113));
    private static readonly SolidColorBrush PendingBrush = new(Color.FromArgb(255, 251, 191, 36));
    private static readonly SolidColorBrush PendingBgBrush = new(Color.FromArgb(36, 251, 191, 36));
    private static readonly SolidColorBrush UnavailableBrush = new(Color.FromArgb(255, 148, 163, 184));
    private static readonly SolidColorBrush UnavailableBgBrush = new(Color.FromArgb(36, 148, 163, 184));
    private static readonly SolidColorBrush StartingBrush = new(Color.FromArgb(255, 56, 189, 248));
    private static readonly SolidColorBrush StartingBgBrush = new(Color.FromArgb(36, 56, 189, 248));

    public MainViewModel ViewModel { get; }

    /// <summary>
    /// Callback determining whether clicking the window Close (X) button should hide the window
    /// to the system tray instead of terminating the application.
    /// </summary>
    public Func<bool>? CanHideToTray { get; set; }

    public bool IsHiddenToTray { get; private set; }

    public MainWindow(MainViewModel viewModel, AppLogger logger)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        InitializeComponent();

        ViewModel.SetUiDispatcher(action =>
        {
            if (DispatcherQueue.HasThreadAccess)
            {
                action();
            }
            else
            {
                DispatcherQueue.TryEnqueue(() => action());
            }
        });

        Title = AppMetadata.AppName;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        TryConfigureMicaBackdrop();
        ConfigureWindowIcon();
        ConfigureWindowSize();

        AppWindow.Closing += OnAppWindowClosing;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    /// <summary>
    /// Marks the window as permitted to close for an explicit application exit.
    /// </summary>
    public void PrepareForExit()
    {
        _allowClose = true;
    }

    /// <summary>
    /// Marks the window as hidden to the system tray on initial launch without displaying it.
    /// </summary>
    public void MarkHiddenToTrayOnLaunch()
    {
        try
        {
            IsHiddenToTray = true;
            AppWindow.Hide();
            _logger.Info("Lifecycle", "MainWindow kept hidden in system tray on startup.");
        }
        catch (Exception ex)
        {
            _logger.Warning("Lifecycle", $"Could not explicitly hide AppWindow during tray launch: {ex.Message}");
        }
    }

    /// <summary>
    /// Restores the single existing window from hidden or minimized state and brings it to the foreground.
    /// </summary>
    public void ShowAndBringToFront()
    {
        try
        {
            IsHiddenToTray = false;
            AppWindow.Show();

            if (AppWindow.Presenter is OverlappedPresenter presenter &&
                presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }

            Activate();

            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd != IntPtr.Zero)
            {
                SetForegroundWindow(hwnd);
            }

            _logger.Info("Lifecycle", "MainWindow restored and brought to foreground.");
        }
        catch (Exception ex)
        {
            _logger.Error("Lifecycle", "Failed to restore MainWindow to foreground.", ex);
        }
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_allowClose && (CanHideToTray?.Invoke() ?? false))
        {
            args.Cancel = true;
            IsHiddenToTray = true;
            AppWindow.Hide();
            _logger.Info("Lifecycle", "MainWindow close intercepted; window hidden to system tray while background capture and forwarding continue.");
            return;
        }

        _logger.Info("Lifecycle", _allowClose
            ? "MainWindow closing for explicit application exit."
            : "MainWindow closing normally (system tray unavailable).");
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    public SolidColorBrush GetStatusBrush(NotificationAccessState state) => state switch
    {
        NotificationAccessState.AccessGranted => GrantedBrush,
        NotificationAccessState.AccessDenied or NotificationAccessState.Error => DeniedBrush,
        NotificationAccessState.NotRequested => PendingBrush,
        _ => UnavailableBrush
    };

    public SolidColorBrush GetStatusBackgroundBrush(NotificationAccessState state) => state switch
    {
        NotificationAccessState.AccessGranted => GrantedBgBrush,
        NotificationAccessState.AccessDenied or NotificationAccessState.Error => DeniedBgBrush,
        NotificationAccessState.NotRequested => PendingBgBrush,
        _ => UnavailableBgBrush
    };

    public SolidColorBrush GetCaptureStatusBrush(CaptureEngineState state) => state switch
    {
        CaptureEngineState.Running => GrantedBrush,
        CaptureEngineState.Starting => StartingBrush,
        CaptureEngineState.PermissionRequired => PendingBrush,
        CaptureEngineState.Error => DeniedBrush,
        _ => UnavailableBrush
    };

    public SolidColorBrush GetCaptureStatusBackgroundBrush(CaptureEngineState state) => state switch
    {
        CaptureEngineState.Running => GrantedBgBrush,
        CaptureEngineState.Starting => StartingBgBrush,
        CaptureEngineState.PermissionRequired => PendingBgBrush,
        CaptureEngineState.Error => DeniedBgBrush,
        _ => UnavailableBgBrush
    };

    public SolidColorBrush GetDeliveryStatusBrush(bool isActive, bool hasError) =>
        hasError ? DeniedBrush :
        isActive ? GrantedBrush :
        UnavailableBrush;

    public SolidColorBrush GetDeliveryStatusBackgroundBrush(bool isActive, bool hasError) =>
        hasError ? DeniedBgBrush :
        isActive ? GrantedBgBrush :
        UnavailableBgBrush;

    public InfoBarSeverity GetFeedbackSeverity(bool isError) =>
        isError ? InfoBarSeverity.Error : InfoBarSeverity.Success;

    public SolidColorBrush GetStartupStatusBrush(WindowsStartupStatus status) => status switch
    {
        WindowsStartupStatus.Enabled or WindowsStartupStatus.EnabledByPolicy => GrantedBrush,
        WindowsStartupStatus.DisabledByUser => PendingBrush,
        WindowsStartupStatus.DisabledByPolicy or WindowsStartupStatus.Error => DeniedBrush,
        _ => UnavailableBrush
    };

    public SolidColorBrush GetStartupStatusBackgroundBrush(WindowsStartupStatus status) => status switch
    {
        WindowsStartupStatus.Enabled or WindowsStartupStatus.EnabledByPolicy => GrantedBgBrush,
        WindowsStartupStatus.DisabledByUser => PendingBgBrush,
        WindowsStartupStatus.DisabledByPolicy or WindowsStartupStatus.Error => DeniedBgBrush,
        _ => UnavailableBgBrush
    };

    public SolidColorBrush GetFilteringModeBrush(int modeIndex) => modeIndex switch
    {
        1 => StartingBrush,
        2 => PendingBrush,
        _ => GrantedBrush
    };

    public SolidColorBrush GetFilteringModeBackgroundBrush(int modeIndex) => modeIndex switch
    {
        1 => StartingBgBrush,
        2 => PendingBgBrush,
        _ => GrantedBgBrush
    };

    public SolidColorBrush GetRelayStatusBrush(bool isConnected) =>
        isConnected ? GrantedBrush : UnavailableBrush;

    public SolidColorBrush GetRelayStatusBackgroundBrush(bool isConnected) =>
        isConnected ? GrantedBgBrush : UnavailableBgBrush;

    private async void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.PairingQrPngBytes))
        {
            await UpdatePairingQrImageAsync(ViewModel.PairingQrPngBytes);
        }
    }

    private async Task UpdatePairingQrImageAsync(byte[]? pngBytes)
    {
        if (pngBytes is null || pngBytes.Length == 0)
        {
            PairingQrImage.Source = null;
            return;
        }

        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(pngBytes.AsBuffer());
            stream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            PairingQrImage.Source = bitmap;
        }
        catch (Exception ex)
        {
            _logger.Warning("UI", $"Failed to render pairing QR image: {ex.Message}");
        }
    }

    private void TryConfigureMicaBackdrop()
    {
        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop();
        }
    }

    private void ConfigureWindowIcon()
    {
        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "SynoraAppIcon.ico");
            if (File.Exists(iconPath))
            {
                AppWindow.SetIcon(iconPath);
            }
            else
            {
                _logger.Warning("UI", $"Window icon asset not found at '{iconPath}'.");
            }
        }
        catch (Exception ex)
        {
            _logger.Warning("UI", $"Could not set AppWindow icon: {ex.Message}");
        }
    }

    private void ConfigureWindowSize()
    {
        try
        {
            AppWindow.Resize(new SizeInt32(820, 880));
        }
        catch (Exception ex)
        {
            _logger.Warning("UI", $"Could not resize AppWindow: {ex.Message}");
        }
    }

    private async void OnPrimaryActionClick(object sender, RoutedEventArgs e)
    {
        switch (ViewModel.AccessState)
        {
            case NotificationAccessState.AccessDenied:
                await ViewModel.OpenPermissionSettingsAsync();
                break;

            case NotificationAccessState.AccessUnavailable:
            case NotificationAccessState.Error:
                ViewModel.RefreshAccess();
                break;

            default:
                await ViewModel.RequestAccessAsync();
                break;
        }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        ViewModel.RefreshAccess();
    }

    private async void OnOpenSettingsClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.OpenPermissionSettingsAsync();
    }

    private async void OnStartCaptureClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.StartCaptureAsync();
    }

    private void OnStopCaptureClick(object sender, RoutedEventArgs e)
    {
        ViewModel.StopCapture();
    }

    private void OnClearNotificationsClick(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearNotifications();
    }

    private void OnTokenPasswordChanged(object sender, RoutedEventArgs e)
    {
        ViewModel.NtfyTokenInput = TokenPasswordBox.Password;
    }

    private async void OnSaveNtfyClick(object sender, RoutedEventArgs e)
    {
        ViewModel.NtfyTokenInput = TokenPasswordBox.Password;
        await ViewModel.SaveNtfySettingsAsync();
    }

    private void OnRemoveNtfyTokenClick(object sender, RoutedEventArgs e)
    {
        ViewModel.RemoveNtfyToken();
    }

    private async void OnSendTestNotificationClick(object sender, RoutedEventArgs e)
    {
        ViewModel.NtfyTokenInput = TokenPasswordBox.Password;
        await ViewModel.SendTestNotificationAsync();
    }

    private void OnAllowAppClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string appKey })
        {
            ViewModel.SetAppRule(appKey, ApplicationForwardingRule.Allow);
        }
    }

    private void OnBlockAppClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string appKey })
        {
            ViewModel.SetAppRule(appKey, ApplicationForwardingRule.Block);
        }
    }

    private void OnResetAppRuleClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string appKey })
        {
            ViewModel.ResetAppRule(appKey);
        }
    }

    private async void OnCheckRelayConnectionClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.CheckRelayConnectionAsync();
    }

    private async void OnStartPairingClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.StartPairingAsync();
    }

    private async void OnRefreshPairingStatusClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.RefreshPairingStatusAsync();
    }

    private async void OnCancelPairingClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.CancelPairingAsync();
    }

    private async void OnDisconnectPairedDeviceClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.DisconnectPairedDeviceAsync();
    }

    private async void OnResetRelayConfigClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.ResetRelayConfigurationAsync();
    }
}
