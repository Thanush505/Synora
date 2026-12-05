using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Synora.Configuration;
using Synora.Logging;
using Synora.ViewModels;
using Synora.Views.Pages;
using Windows.Graphics;
using WinRT.Interop;

namespace Synora.Views;

/// <summary>
/// Primary desktop shell window hosting sidebar navigation, live status footer,
/// page routing, and system tray hide/restore integration.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly AppLogger _logger;
    private readonly PageNavigationContext _navContext;
    private readonly SolidColorBrush _activeNavBg;
    private readonly SolidColorBrush _activeNavBorder;
    private readonly SolidColorBrush _transparentBrush = new(Windows.UI.Color.FromArgb(0, 0, 0, 0));
    private readonly SolidColorBrush _primaryTextBrush = new(Windows.UI.Color.FromArgb(255, 248, 250, 252));
    private readonly SolidColorBrush _secondaryTextBrush = new(Windows.UI.Color.FromArgb(255, 148, 163, 184));

    private bool _allowClose;
    private bool _isSidebarCollapsed;
    private bool _userToggledSidebar;
    private string _activeRoute = UiStateHelper.NavOverview;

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

        _activeNavBg = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 35, 40, 51));
        _activeNavBorder = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 48, 55, 70));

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

        _navContext = new PageNavigationContext(ViewModel, NavigateTo, _logger);

        Title = AppMetadata.AppName;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        TryConfigureMicaBackdrop();
        ConfigureWindowIcon();
        ConfigureWindowSize();

        AppWindow.Closing += OnAppWindowClosing;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        UpdateFooterStatusIndicators();
        NavigateTo(UiStateHelper.NavOverview, suppressTransition: true);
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

    public void NavigateTo(string routeKey) => NavigateTo(routeKey, suppressTransition: false);

    private void NavigateTo(string routeKey, bool suppressTransition)
    {
        Type targetPage = routeKey switch
        {
            UiStateHelper.NavForwarding => typeof(ForwardingPage),
            UiStateHelper.NavCapture => typeof(CapturePage),
            UiStateHelper.NavApplications => typeof(ApplicationsPage),
            UiStateHelper.NavActivity => typeof(ActivityPage),
            UiStateHelper.NavRelay => typeof(RelayPage),
            UiStateHelper.NavSettings => typeof(SettingsPage),
            _ => typeof(OverviewPage)
        };

        string normalizedRoute = routeKey switch
        {
            UiStateHelper.NavForwarding or
            UiStateHelper.NavCapture or
            UiStateHelper.NavApplications or
            UiStateHelper.NavActivity or
            UiStateHelper.NavRelay or
            UiStateHelper.NavSettings => routeKey,
            _ => UiStateHelper.NavOverview
        };

        if (ContentFrame.CurrentSourcePageType == targetPage && !suppressTransition)
        {
            return;
        }

        string previousRoute = _activeRoute;
        _activeRoute = normalizedRoute;
        UpdateActiveNavVisuals();

        NavigationTransitionInfo transition = suppressTransition
            ? new SuppressNavigationTransitionInfo()
            : new EntranceNavigationTransitionInfo();

        try
        {
            NavigationErrorBanner.IsOpen = false;
            NavigationErrorBanner.Visibility = Visibility.Collapsed;
            ContentFrame.Navigate(targetPage, _navContext, transition);
        }
        catch (Exception ex)
        {
            _activeRoute = previousRoute;
            UpdateActiveNavVisuals();
            ReportNavigationFailure(normalizedRoute, targetPage, ex);
        }
    }

    private void OnContentFrameNavigationFailed(object sender, Microsoft.UI.Xaml.Navigation.NavigationFailedEventArgs e)
    {
        e.Handled = true;
        ReportNavigationFailure(_activeRoute, e.SourcePageType, e.Exception);
    }

    private void ReportNavigationFailure(string routeKey, Type targetPage, Exception ex)
    {
        _logger.Error("Navigation", $"Failed to navigate to route '{routeKey}' ({targetPage.Name}).", ex);
        NavigationErrorBanner.Message = $"Could not load '{routeKey}' ({targetPage.Name}): {ex.Message}";
        NavigationErrorBanner.Visibility = Visibility.Visible;
        NavigationErrorBanner.IsOpen = true;
    }

    private void OnNavigationErrorBannerClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        NavigationErrorBanner.Visibility = Visibility.Collapsed;
    }

    private void OnUpdateBannerClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton)
        {
            ViewModel.DismissUpdateBanner();
        }
    }

    private void OnViewUpdateFromBannerClick(object sender, RoutedEventArgs e)
    {
        ViewModel.DismissUpdateBanner();
        NavigateTo(UiStateHelper.NavSettings);
    }

    private void OnNavItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string routeKey })
        {
            NavigateTo(routeKey);
        }
    }

    private void OnToggleSidebarClick(object sender, RoutedEventArgs e)
    {
        _userToggledSidebar = true;
        ApplySidebarCollapsed(!_isSidebarCollapsed);
    }

    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_userToggledSidebar)
        {
            bool shouldCollapse = e.NewSize.Width < 860;
            if (shouldCollapse != _isSidebarCollapsed)
            {
                ApplySidebarCollapsed(shouldCollapse);
            }
        }
    }

    private void ApplySidebarCollapsed(bool collapsed)
    {
        _isSidebarCollapsed = collapsed;
        SidebarColumn.Width = new GridLength(collapsed ? 66 : 232);

        Visibility labelVis = collapsed ? Visibility.Collapsed : Visibility.Visible;
        SidebarSectionLabel.Visibility = labelVis;
        NavOverviewText.Visibility = labelVis;
        NavForwardingText.Visibility = labelVis;
        NavCaptureText.Visibility = labelVis;
        NavApplicationsText.Visibility = labelVis;
        NavActivityText.Visibility = labelVis;
        NavRelayText.Visibility = labelVis;
        NavSettingsText.Visibility = labelVis;
        SidebarStatusFooter.Visibility = labelVis;
    }

    private void UpdateActiveNavVisuals()
    {
        SetNavState(NavOverviewBtn, NavOverviewIndicator, NavOverviewText, _activeRoute == UiStateHelper.NavOverview);
        SetNavState(NavForwardingBtn, NavForwardingIndicator, NavForwardingText, _activeRoute == UiStateHelper.NavForwarding);
        SetNavState(NavCaptureBtn, NavCaptureIndicator, NavCaptureText, _activeRoute == UiStateHelper.NavCapture);
        SetNavState(NavApplicationsBtn, NavApplicationsIndicator, NavApplicationsText, _activeRoute == UiStateHelper.NavApplications);
        SetNavState(NavActivityBtn, NavActivityIndicator, NavActivityText, _activeRoute == UiStateHelper.NavActivity);
        SetNavState(NavRelayBtn, NavRelayIndicator, NavRelayText, _activeRoute == UiStateHelper.NavRelay);
        SetNavState(NavSettingsBtn, NavSettingsIndicator, NavSettingsText, _activeRoute == UiStateHelper.NavSettings);
    }

    private void SetNavState(Button button, Border indicator, TextBlock label, bool isActive)
    {
        button.Background = isActive ? _activeNavBg : _transparentBrush;
        button.BorderBrush = isActive ? _activeNavBorder : _transparentBrush;
        indicator.Visibility = isActive ? Visibility.Visible : Visibility.Collapsed;
        label.Foreground = isActive ? _primaryTextBrush : _secondaryTextBrush;
        label.FontWeight = isActive
            ? Microsoft.UI.Text.FontWeights.SemiBold
            : Microsoft.UI.Text.FontWeights.Normal;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.CaptureState)
            or nameof(MainViewModel.IsDeliveryActive)
            or nameof(MainViewModel.HasDeliveryError)
            or nameof(MainViewModel.DeliveryStatusBadgeText)
            or nameof(MainViewModel.NtfyForwardingEnabled))
        {
            UpdateFooterStatusIndicators();
        }
    }

    private void UpdateFooterStatusIndicators()
    {
        (SolidColorBrush capFg, _, _) = UiStateHelper.GetToneBrushes(UiStateHelper.GetCaptureTone(ViewModel.CaptureState));
        FooterCaptureDot.Fill = capFg;

        (SolidColorBrush delFg, _, _) = UiStateHelper.GetToneBrushes(UiStateHelper.GetDeliveryTone(ViewModel));
        FooterDeliveryDot.Fill = delFg;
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
            AppWindow.Resize(new SizeInt32(1140, 780));
        }
        catch (Exception ex)
        {
            _logger.Warning("UI", $"Could not resize AppWindow: {ex.Message}");
        }
    }
}
