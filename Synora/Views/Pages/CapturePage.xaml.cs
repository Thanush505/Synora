using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Synora.Models;
using Synora.ViewModels;

namespace Synora.Views.Pages;

/// <summary>
/// Dedicated notification access permission and live capture feed page.
/// </summary>
public sealed partial class CapturePage : Page
{
    public MainViewModel ViewModel { get; private set; } = null!;

    public CapturePage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PageNavigationContext ctx)
        {
            ViewModel = ctx.ViewModel;
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            Bindings.Update();
            UpdatePills();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        base.OnNavigatedFrom(e);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.AccessState)
            or nameof(MainViewModel.StatusBadgeText)
            or nameof(MainViewModel.CaptureState)
            or nameof(MainViewModel.CaptureStatusBadgeText))
        {
            UpdatePills();
        }
    }

    private void UpdatePills()
    {
        if (ViewModel is null)
        {
            return;
        }

        PermissionStatusPill.Text = ViewModel.StatusBadgeText;
        PermissionStatusPill.Tone = UiStateHelper.GetAccessTone(ViewModel.AccessState);

        CaptureEnginePill.Text = ViewModel.CaptureStatusBadgeText;
        CaptureEnginePill.Tone = UiStateHelper.GetCaptureTone(ViewModel.CaptureState);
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

    private void OnRefreshClick(object sender, RoutedEventArgs e) => ViewModel.RefreshAccess();
    private async void OnOpenSettingsClick(object sender, RoutedEventArgs e) => await ViewModel.OpenPermissionSettingsAsync();
    private async void OnStartCaptureClick(object sender, RoutedEventArgs e) => await ViewModel.StartCaptureAsync();
    private void OnStopCaptureClick(object sender, RoutedEventArgs e) => ViewModel.StopCapture();
    private void OnClearNotificationsClick(object sender, RoutedEventArgs e) => ViewModel.ClearNotifications();
}
