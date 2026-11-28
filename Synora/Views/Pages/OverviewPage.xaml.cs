using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Synora.Models;
using Synora.ViewModels;

namespace Synora.Views.Pages;

/// <summary>
/// Overview dashboard presenting live operational status, direct ntfy.sh route clarity,
/// contextual setup guidance, quick actions, and recent captured notifications.
/// </summary>
public sealed partial class OverviewPage : Page
{
    private PageNavigationContext? _context;
    private string _heroActionKey = string.Empty;
    private readonly ObservableCollection<CapturedNotification> _recentNotifications = [];
    private readonly ObservableCollection<SetupGuidanceItem> _setupGuidanceItems = [];

    public MainViewModel ViewModel { get; private set; } = null!;

    public OverviewPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PageNavigationContext ctx)
        {
            _context = ctx;
            ViewModel = ctx.ViewModel;

            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            ViewModel.CapturedNotifications.CollectionChanged += OnCapturedCollectionChanged;

            SetupGuidanceRepeater.ItemsSource = _setupGuidanceItems;
            RecentNotificationsRepeater.ItemsSource = _recentNotifications;

            Bindings.Update();
            RefreshDerivedOverviewState();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            ViewModel.CapturedNotifications.CollectionChanged -= OnCapturedCollectionChanged;
        }

        base.OnNavigatedFrom(e);
    }

    public InfoBarSeverity GetFeedbackSeverity(bool isError) =>
        isError ? InfoBarSeverity.Error : InfoBarSeverity.Success;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        RefreshDerivedOverviewState();
    }

    private void OnCapturedCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncRecentNotifications();
    }

    private void RefreshDerivedOverviewState()
    {
        if (ViewModel is null)
        {
            return;
        }

        OverviewHeroState hero = UiStateHelper.ComputeOverviewHero(ViewModel);
        _heroActionKey = hero.PrimaryActionKey;
        HeroTitleText.Text = hero.Title;
        HeroSubtitleText.Text = hero.Subtitle;
        HeroStatusPill.Text = hero.BadgeText;
        HeroStatusPill.Tone = hero.Tone;
        HeroPrimaryActionBtn.Content = hero.PrimaryActionLabel;
        HeroPrimaryActionBtn.IsEnabled = hero.IsPrimaryActionEnabled;
        (SolidColorBrush heroFg, _, _) = UiStateHelper.GetToneBrushes(hero.Tone);
        HeroAccentBar.Background = heroFg;

        CaptureCardPill.Text = ViewModel.CaptureStatusBadgeText;
        CaptureCardPill.Tone = UiStateHelper.GetCaptureTone(ViewModel.CaptureState);

        DeliveryCardPill.Text = ViewModel.DeliveryStatusBadgeText;
        DeliveryCardPill.Tone = UiStateHelper.GetDeliveryTone(ViewModel);

        RelayCardPill.Text = ViewModel.IsPairedToIos
            ? (ViewModel.IsRelayForwardingEnabled ? "Paired • Active" : "Paired • Paused")
            : ViewModel.RelayStatusBadgeText;
        RelayCardPill.Tone = UiStateHelper.GetRelayTone(ViewModel.IsRelayConnected, ViewModel.IsPairedToIos);
        RelaySummaryText.Text = ViewModel.IsPairedToIos
            ? $"Paired with {ViewModel.PairedIosDeviceName}. Relay forwarding is {(ViewModel.IsRelayForwardingEnabled ? "enabled" : "disabled")}."
            : "Optional companion route for direct APNs pairing. Not used by direct ntfy.sh forwarding.";

        List<SetupGuidanceItem> guidance = UiStateHelper.BuildSetupGuidance(ViewModel);
        _setupGuidanceItems.Clear();
        foreach (SetupGuidanceItem item in guidance)
        {
            _setupGuidanceItems.Add(item);
        }

        SetupGuidanceCard.Visibility = _setupGuidanceItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SyncRecentNotifications();
    }

    private void SyncRecentNotifications()
    {
        if (ViewModel is null)
        {
            return;
        }

        _recentNotifications.Clear();
        int count = Math.Min(4, ViewModel.CapturedNotifications.Count);
        for (int i = 0; i < count; i++)
        {
            _recentNotifications.Add(ViewModel.CapturedNotifications[i]);
        }
    }

    private async Task ExecuteActionKeyAsync(string actionKey)
    {
        if (ViewModel is null || _context is null)
        {
            return;
        }

        switch (actionKey)
        {
            case "access":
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
                break;

            case "start-capture":
                await ViewModel.StartCaptureAsync();
                break;

            case "send-test":
                await ViewModel.SendTestNotificationAsync();
                break;

            case "nav-forwarding":
                _context.NavigateTo(UiStateHelper.NavForwarding);
                break;

            case "nav-capture":
                _context.NavigateTo(UiStateHelper.NavCapture);
                break;

            case "nav-applications":
                _context.NavigateTo(UiStateHelper.NavApplications);
                break;

            case "nav-settings":
                _context.NavigateTo(UiStateHelper.NavSettings);
                break;
        }
    }

    private async void OnHeroPrimaryActionClick(object sender, RoutedEventArgs e)
    {
        await ExecuteActionKeyAsync(_heroActionKey);
    }

    private async void OnGuidanceActionClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            await ExecuteActionKeyAsync(key);
        }
    }

    private async void OnStartCaptureClick(object sender, RoutedEventArgs e) => await ViewModel.StartCaptureAsync();
    private void OnStopCaptureClick(object sender, RoutedEventArgs e) => ViewModel.StopCapture();
    private async void OnSendTestNotificationClick(object sender, RoutedEventArgs e) => await ViewModel.SendTestNotificationAsync();
    private void OnGoToForwardingClick(object sender, RoutedEventArgs e) => _context?.NavigateTo(UiStateHelper.NavForwarding);
    private void OnGoToCaptureClick(object sender, RoutedEventArgs e) => _context?.NavigateTo(UiStateHelper.NavCapture);
    private void OnGoToApplicationsClick(object sender, RoutedEventArgs e) => _context?.NavigateTo(UiStateHelper.NavApplications);
    private void OnGoToActivityClick(object sender, RoutedEventArgs e) => _context?.NavigateTo(UiStateHelper.NavActivity);
}
