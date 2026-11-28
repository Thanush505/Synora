using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Synora.Configuration;
using Synora.ViewModels;

namespace Synora.Views.Pages;

/// <summary>
/// Application filtering configuration page with searchable discovered apps and per-app rules.
/// </summary>
public sealed partial class ApplicationsPage : Page
{
    public MainViewModel ViewModel { get; private set; } = null!;
    public ObservableCollection<DiscoveredAppItemViewModel> FilteredApplications { get; } = [];

    public ApplicationsPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PageNavigationContext ctx)
        {
            ViewModel = ctx.ViewModel;
            AppsRepeater.ItemsSource = FilteredApplications;

            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            ViewModel.DiscoveredApplications.CollectionChanged += OnDiscoveredAppsChanged;

            Bindings.Update();
            UpdateModePill();
            RefreshFilteredApps();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        if (ViewModel is not null)
        {
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            ViewModel.DiscoveredApplications.CollectionChanged -= OnDiscoveredAppsChanged;
        }

        base.OnNavigatedFrom(e);
    }

    public InfoBarSeverity GetFeedbackSeverity(bool isError) =>
        isError ? InfoBarSeverity.Error : InfoBarSeverity.Success;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.FilteringModeIndex)
            or nameof(MainViewModel.FilteringModeBadgeText))
        {
            UpdateModePill();
        }
    }

    private void OnDiscoveredAppsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshFilteredApps();
    }

    private void UpdateModePill()
    {
        if (ViewModel is null)
        {
            return;
        }

        FilterModePill.Text = ViewModel.FilteringModeBadgeText;
        FilterModePill.Tone = UiStateHelper.GetFilteringTone(ViewModel.FilteringModeIndex);
    }

    private void RefreshFilteredApps()
    {
        if (ViewModel is null)
        {
            return;
        }

        string query = AppSearchBox.Text?.Trim() ?? string.Empty;
        FilteredApplications.Clear();

        foreach (DiscoveredAppItemViewModel app in ViewModel.DiscoveredApplications)
        {
            if (string.IsNullOrEmpty(query)
                || app.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || app.IdentifierDisplay.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                FilteredApplications.Add(app);
            }
        }

        NoSearchMatchesBanner.Visibility =
            ViewModel.HasDiscoveredApps && FilteredApplications.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        RefreshFilteredApps();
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
}
