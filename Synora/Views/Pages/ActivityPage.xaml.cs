using System.Collections.ObjectModel;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Synora.ViewModels;

namespace Synora.Views.Pages;

/// <summary>
/// Activity and structured read-only diagnostic log viewer page.
/// </summary>
public sealed partial class ActivityPage : Page
{
    private List<LogEntryItem> _allEntries = [];
    private readonly ObservableCollection<LogEntryItem> _displayedLogs = [];

    public MainViewModel ViewModel { get; private set; } = null!;

    public ActivityPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PageNavigationContext ctx)
        {
            ViewModel = ctx.ViewModel;
            LogsRepeater.ItemsSource = _displayedLogs;
            Bindings.Update();
            ReloadLogs();
        }
    }

    private void ReloadLogs()
    {
        if (ViewModel is null)
        {
            return;
        }

        _allEntries = UiStateHelper.ReadRecentLogEntries(ViewModel.LogFilePath, maxEntries: 200);
        ApplyLevelFilter();
    }

    private void ApplyLevelFilter()
    {
        if (LogsRepeater is null)
        {
            return;
        }

        int mode = LevelFilterBox.SelectedIndex;
        _displayedLogs.Clear();

        foreach (LogEntryItem entry in _allEntries)
        {
            bool include = mode switch
            {
                1 => entry.Level == "INFO",
                2 => entry.Level is "WARN" or "ERROR",
                3 => entry.Level == "ERROR",
                _ => true
            };

            if (include)
            {
                _displayedLogs.Add(entry);
            }
        }

        LogCountSubtitle.Text = $"Showing {_displayedLogs.Count} of {_allEntries.Count} recent entries (newest first).";
        EmptyLogsBanner.Visibility = _displayedLogs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRefreshLogsClick(object sender, RoutedEventArgs e)
    {
        ReloadLogs();
    }

    private void OnLevelFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyLevelFilter();
    }

    private void OnCopyLogPathClick(object sender, RoutedEventArgs e)
    {
        if (UiStateHelper.CopyTextToClipboard(ViewModel.LogFilePath))
        {
            ShowCopyFeedback("Log file path copied to clipboard.");
        }
    }

    private void OnCopyRecentDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Synora Version: {ViewModel.AppVersion}");
        sb.AppendLine($"Package: {ViewModel.PackageIdentityDisplay}");
        sb.AppendLine($"Permission: {ViewModel.StatusBadgeText} ({ViewModel.RawApiStatus})");
        sb.AppendLine($"Capture: {ViewModel.CaptureStatusBadgeText}");
        sb.AppendLine($"ntfy Delivery: {ViewModel.DeliveryStatusBadgeText} ({ViewModel.DeliveryStatsLabel})");
        sb.AppendLine($"Recent Log Entries ({Math.Min(25, _displayedLogs.Count)}):");

        int limit = Math.Min(25, _displayedLogs.Count);
        for (int i = 0; i < limit; i++)
        {
            LogEntryItem item = _displayedLogs[i];
            sb.AppendLine($"[{item.Timestamp}] [{item.Level}] [{item.Category}] {item.Message}");
        }

        if (UiStateHelper.CopyTextToClipboard(sb.ToString()))
        {
            ShowCopyFeedback("Diagnostics summary copied to clipboard.");
        }
    }

    private void ShowCopyFeedback(string message)
    {
        CopyFeedbackBar.Message = message;
        CopyFeedbackBar.IsOpen = true;
        CopyFeedbackBar.Visibility = Visibility.Visible;
    }
}
