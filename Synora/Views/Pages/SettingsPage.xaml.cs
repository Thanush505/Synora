using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Synora.ViewModels;

namespace Synora.Views.Pages;

/// <summary>
/// Application preferences, Windows startup, tray behavior, and package diagnostics page.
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
            UpdateStartupPill();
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
            or nameof(MainViewModel.StartupStatusBadgeText))
        {
            UpdateStartupPill();
        }
    }

    private void UpdateStartupPill()
    {
        if (ViewModel is null)
        {
            return;
        }

        StartupStatusPill.Text = ViewModel.StartupStatusBadgeText;
        StartupStatusPill.Tone = UiStateHelper.GetStartupTone(ViewModel.StartupStatus);
    }

    private void OnCopyLogPathClick(object sender, RoutedEventArgs e)
    {
        UiStateHelper.CopyTextToClipboard(ViewModel.LogFilePath);
    }
}
