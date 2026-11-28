using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Synora.ViewModels;

namespace Synora.Views.Pages;

/// <summary>
/// Dedicated ntfy outbound delivery configuration, testing, and status page.
/// </summary>
public sealed partial class ForwardingPage : Page
{
    public MainViewModel ViewModel { get; private set; } = null!;

    public ForwardingPage()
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
            UpdateStatusPill();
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

    public InfoBarSeverity GetFeedbackSeverity(bool isError) =>
        isError ? InfoBarSeverity.Error : InfoBarSeverity.Success;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.DeliveryStatusBadgeText)
            or nameof(MainViewModel.IsDeliveryActive)
            or nameof(MainViewModel.HasDeliveryError)
            or nameof(MainViewModel.NtfyForwardingEnabled))
        {
            UpdateStatusPill();
        }
    }

    private void UpdateStatusPill()
    {
        if (ViewModel is null)
        {
            return;
        }

        ForwardingStatusPill.Text = ViewModel.DeliveryStatusBadgeText;
        ForwardingStatusPill.Tone = UiStateHelper.GetDeliveryTone(ViewModel);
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
}
