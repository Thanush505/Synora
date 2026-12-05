using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Synora.ViewModels;
using Windows.System;

namespace Synora.Views.Pages;

/// <summary>
/// Application preferences, Windows startup, tray behavior, updates, and package diagnostics page.
/// </summary>
public sealed partial class SettingsPage : Page
{
    public MainViewModel ViewModel { get; private set; } = null!;

    public SettingsPage()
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
            UpdateStatusPills();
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
        if (e.PropertyName is nameof(MainViewModel.StartupStatus)
            or nameof(MainViewModel.StartupStatusBadgeText)
            or nameof(MainViewModel.UpdateState)
            or nameof(MainViewModel.UpdateStatusBadgeText))
        {
            UpdateStatusPills();
        }
    }

    private void UpdateStatusPills()
    {
        if (ViewModel is null)
        {
            return;
        }

        StartupStatusPill.Text = ViewModel.StartupStatusBadgeText;
        StartupStatusPill.Tone = UiStateHelper.GetStartupTone(ViewModel.StartupStatus);

        UpdateStatusPill.Text = ViewModel.UpdateStatusBadgeText;
        UpdateStatusPill.Tone = UiStateHelper.GetUpdateTone(ViewModel.UpdateState);
    }

    private async void OnCheckForUpdatesClick(object sender, RoutedEventArgs e) => await ViewModel.CheckForUpdatesAsync();
    private async void OnDownloadUpdateClick(object sender, RoutedEventArgs e) => await ViewModel.DownloadUpdateAsync();
    private async void OnInstallUpdateClick(object sender, RoutedEventArgs e) => await ViewModel.InstallUpdateAsync();
    private void OnRemindMeLaterClick(object sender, RoutedEventArgs e) => ViewModel.PostponeUpdate();

    private async void OnOpenReleasePageClick(object sender, RoutedEventArgs e)
    {
        if (Uri.TryCreate(ViewModel.UpdateReleaseHtmlUrl, UriKind.Absolute, out Uri? uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            await Launcher.LaunchUriAsync(uri);
        }
    }

    private void OnCopyLogPathClick(object sender, RoutedEventArgs e)
    {
        UiStateHelper.CopyTextToClipboard(ViewModel.LogFilePath);
    }
}
