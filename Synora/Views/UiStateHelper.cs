using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Media;
using Synora.Configuration;
using Synora.Logging;
using Synora.Models;
using Synora.Services;
using Synora.ViewModels;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace Synora.Views;

/// <summary>
/// Visual semantic tones shared across Synora's UI components and status indicators.
/// </summary>
public enum StatusTone
{
    Neutral = 0,
    Success = 1,
    Warning = 2,
    Error = 3,
    Info = 4,
    Accent = 5
}

/// <summary>
/// Navigation payload passed to dedicated shell pages so every page binds directly
/// to the single shared MainViewModel instance without touching backend services.
/// </summary>
public sealed class PageNavigationContext
{
    public PageNavigationContext(MainViewModel viewModel, Action<string> navigateTo, AppLogger logger)
    {
        ViewModel = viewModel;
        NavigateTo = navigateTo;
        Logger = logger;
    }

    public MainViewModel ViewModel { get; }
    public Action<string> NavigateTo { get; }
    public AppLogger Logger { get; }
}

/// <summary>
/// Presentation item for a parsed line in Synora's existing log file.
/// </summary>
public sealed class LogEntryItem
{
    public LogEntryItem(string timestamp, string level, string category, string message, StatusTone tone)
    {
        Timestamp = timestamp;
        Level = level;
        Category = category;
        Message = message;
        Tone = tone;
    }

    public string Timestamp { get; }
    public string Level { get; }
    public string Category { get; }
    public string Message { get; }
    public StatusTone Tone { get; }
}

/// <summary>
/// Derived Overview hero state computed strictly from real MainViewModel state.
/// </summary>
public sealed class OverviewHeroState
{
    public OverviewHeroState(
        string title,
        string subtitle,
        string badgeText,
        StatusTone tone,
        string primaryActionLabel,
        string primaryActionKey,
        bool isPrimaryActionEnabled)
    {
        Title = title;
        Subtitle = subtitle;
        BadgeText = badgeText;
        Tone = tone;
        PrimaryActionLabel = primaryActionLabel;
        PrimaryActionKey = primaryActionKey;
        IsPrimaryActionEnabled = isPrimaryActionEnabled;
    }

    public string Title { get; }
    public string Subtitle { get; }
    public string BadgeText { get; }
    public StatusTone Tone { get; }
    public string PrimaryActionLabel { get; }
    public string PrimaryActionKey { get; }
    public bool IsPrimaryActionEnabled { get; }
}

/// <summary>
/// Actionable onboarding/recovery step shown on Overview only when relevant state is incomplete.
/// </summary>
public sealed class SetupGuidanceItem
{
    public SetupGuidanceItem(string title, string description, string actionLabel, string actionKey, StatusTone tone)
    {
        Title = title;
        Description = description;
        ActionLabel = actionLabel;
        ActionKey = actionKey;
        Tone = tone;
    }

    public string Title { get; }
    public string Description { get; }
    public string ActionLabel { get; }
    public string ActionKey { get; }
    public StatusTone Tone { get; }
}

/// <summary>
/// Pure UI presentation helpers mapping existing ViewModel state into consistent colors,
/// Overview guidance, clipboard utilities, and read-only log file parsing.
/// </summary>
public static partial class UiStateHelper
{
    public const string NavOverview = "overview";
    public const string NavForwarding = "forwarding";
    public const string NavCapture = "capture";
    public const string NavApplications = "applications";
    public const string NavActivity = "activity";
    public const string NavRelay = "relay";
    public const string NavSettings = "settings";

    private static readonly SolidColorBrush SuccessFg = new(Color.FromArgb(255, 52, 211, 153));
    private static readonly SolidColorBrush SuccessBg = new(Color.FromArgb(30, 52, 211, 153));
    private static readonly SolidColorBrush SuccessBorder = new(Color.FromArgb(77, 52, 211, 153));

    private static readonly SolidColorBrush WarningFg = new(Color.FromArgb(255, 251, 191, 36));
    private static readonly SolidColorBrush WarningBg = new(Color.FromArgb(30, 251, 191, 36));
    private static readonly SolidColorBrush WarningBorder = new(Color.FromArgb(77, 251, 191, 36));

    private static readonly SolidColorBrush ErrorFg = new(Color.FromArgb(255, 248, 113, 113));
    private static readonly SolidColorBrush ErrorBg = new(Color.FromArgb(30, 248, 113, 113));
    private static readonly SolidColorBrush ErrorBorder = new(Color.FromArgb(77, 248, 113, 113));

    private static readonly SolidColorBrush InfoFg = new(Color.FromArgb(255, 56, 189, 248));
    private static readonly SolidColorBrush InfoBg = new(Color.FromArgb(30, 56, 189, 248));
    private static readonly SolidColorBrush InfoBorder = new(Color.FromArgb(77, 56, 189, 248));

    private static readonly SolidColorBrush AccentFg = new(Color.FromArgb(255, 240, 106, 78));
    private static readonly SolidColorBrush AccentBg = new(Color.FromArgb(36, 240, 106, 78));
    private static readonly SolidColorBrush AccentBorder = new(Color.FromArgb(85, 240, 106, 78));

    private static readonly SolidColorBrush NeutralFg = new(Color.FromArgb(255, 148, 163, 184));
    private static readonly SolidColorBrush NeutralBg = new(Color.FromArgb(30, 148, 163, 184));
    private static readonly SolidColorBrush NeutralBorder = new(Color.FromArgb(64, 148, 163, 184));

    [GeneratedRegex(@"^\[(?<ts>[^\]]+)\]\s+\[(?<lvl>[^\]]+)\]\s+\[(?<cat>[^\]]+)\]\s*(?<msg>.*)$")]
    private static partial Regex LogLineRegex();

    public static (SolidColorBrush Foreground, SolidColorBrush Background, SolidColorBrush Border) GetToneBrushes(StatusTone tone) =>
        tone switch
        {
            StatusTone.Success => (SuccessFg, SuccessBg, SuccessBorder),
            StatusTone.Warning => (WarningFg, WarningBg, WarningBorder),
            StatusTone.Error => (ErrorFg, ErrorBg, ErrorBorder),
            StatusTone.Info => (InfoFg, InfoBg, InfoBorder),
            StatusTone.Accent => (AccentFg, AccentBg, AccentBorder),
            _ => (NeutralFg, NeutralBg, NeutralBorder)
        };

    public static StatusTone GetAccessTone(NotificationAccessState state) => state switch
    {
        NotificationAccessState.AccessGranted => StatusTone.Success,
        NotificationAccessState.AccessDenied or NotificationAccessState.Error => StatusTone.Error,
        NotificationAccessState.NotRequested => StatusTone.Warning,
        _ => StatusTone.Neutral
    };

    public static StatusTone GetCaptureTone(CaptureEngineState state) => state switch
    {
        CaptureEngineState.Running => StatusTone.Success,
        CaptureEngineState.Starting => StatusTone.Info,
        CaptureEngineState.PermissionRequired => StatusTone.Warning,
        CaptureEngineState.Error => StatusTone.Error,
        _ => StatusTone.Neutral
    };

    public static StatusTone GetDeliveryTone(MainViewModel vm)
    {
        if (vm.HasDeliveryError)
        {
            return StatusTone.Error;
        }

        if (string.Equals(vm.DeliveryStatusBadgeText, "Retrying", StringComparison.OrdinalIgnoreCase))
        {
            return StatusTone.Warning;
        }

        if (vm.IsDeliveryActive)
        {
            return StatusTone.Success;
        }

        if (vm.NtfyForwardingEnabled)
        {
            return StatusTone.Warning;
        }

        return StatusTone.Neutral;
    }

    public static StatusTone GetStartupTone(WindowsStartupStatus status) => status switch
    {
        WindowsStartupStatus.Enabled or WindowsStartupStatus.EnabledByPolicy => StatusTone.Success,
        WindowsStartupStatus.DisabledByUser => StatusTone.Warning,
        WindowsStartupStatus.DisabledByPolicy or WindowsStartupStatus.Error => StatusTone.Error,
        _ => StatusTone.Neutral
    };

    public static StatusTone GetFilteringTone(int modeIndex) => modeIndex switch
    {
        1 => StatusTone.Info,
        2 => StatusTone.Warning,
        _ => StatusTone.Success
    };

    public static StatusTone GetAppForwardingTone(bool willForward) =>
        willForward ? StatusTone.Success : StatusTone.Error;

    public static StatusTone GetUpdateTone(UpdateState state) => state switch
    {
        UpdateState.UpToDate or UpdateState.ReadyToInstall => StatusTone.Success,
        UpdateState.UpdateAvailable or UpdateState.InstallPendingRestart => StatusTone.Accent,
        UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing => StatusTone.Info,
        UpdateState.Error => StatusTone.Error,
        _ => StatusTone.Neutral
    };

    public static StatusTone GetRelayTone(bool isConnected, bool isPaired) =>
        isConnected && isPaired ? StatusTone.Success :
        isConnected ? StatusTone.Info :
        StatusTone.Neutral;

    public static OverviewHeroState ComputeOverviewHero(MainViewModel vm)
    {
        bool anyForwardingReady = vm.IsDeliveryActive || (vm.IsPairedToIos && vm.IsRelayForwardingEnabled);

        if (vm.AccessState != NotificationAccessState.AccessGranted)
        {
            return new OverviewHeroState(
                title: "Notification access required",
                subtitle: vm.StatusHeadline + ". Grant Windows permission so Synora can capture live desktop toast notifications.",
                badgeText: vm.StatusBadgeText,
                tone: GetAccessTone(vm.AccessState),
                primaryActionLabel: vm.PrimaryActionText,
                primaryActionKey: "access",
                isPrimaryActionEnabled: vm.IsPrimaryActionEnabled);
        }

        if (vm.HasCaptureError)
        {
            return new OverviewHeroState(
                title: "Capture engine needs attention",
                subtitle: vm.CaptureErrorText,
                badgeText: vm.CaptureStatusBadgeText,
                tone: StatusTone.Error,
                primaryActionLabel: "Retry Capture",
                primaryActionKey: "start-capture",
                isPrimaryActionEnabled: vm.CanStartCapture);
        }

        if (vm.HasDeliveryError)
        {
            return new OverviewHeroState(
                title: "Delivery issue detected",
                subtitle: vm.DeliveryStatusMessage,
                badgeText: vm.DeliveryStatusBadgeText,
                tone: StatusTone.Error,
                primaryActionLabel: "Open Forwarding",
                primaryActionKey: "nav-forwarding",
                isPrimaryActionEnabled: true);
        }

        if (!vm.NtfyForwardingEnabled && !(vm.IsPairedToIos && vm.IsRelayForwardingEnabled))
        {
            bool hasTopic = !string.IsNullOrWhiteSpace(vm.NtfyTopic);
            return new OverviewHeroState(
                title: hasTopic ? "Forwarding is currently paused" : "Finish ntfy topic setup",
                subtitle: hasTopic
                    ? "Your ntfy configuration is saved, but live forwarding is turned off. Enable forwarding to deliver live notifications to your iPhone."
                    : "Enter a unique ntfy topic in Forwarding to start pushing live Windows notifications straight to your iPhone.",
                badgeText: hasTopic ? "Paused" : "Setup Incomplete",
                tone: StatusTone.Warning,
                primaryActionLabel: hasTopic ? "Open Forwarding" : "Configure ntfy",
                primaryActionKey: "nav-forwarding",
                isPrimaryActionEnabled: true);
        }

        if (vm.NtfyForwardingEnabled && !vm.IsDeliveryActive)
        {
            return new OverviewHeroState(
                title: "ntfy configuration needs attention",
                subtitle: vm.DeliveryStatusMessage,
                badgeText: vm.DeliveryStatusBadgeText,
                tone: StatusTone.Warning,
                primaryActionLabel: "Review Forwarding",
                primaryActionKey: "nav-forwarding",
                isPrimaryActionEnabled: true);
        }

        if (vm.CaptureState != CaptureEngineState.Running && vm.CaptureState != CaptureEngineState.Starting)
        {
            return new OverviewHeroState(
                title: "Ready to start monitoring",
                subtitle: "Windows permission and outbound delivery are ready. Start capture to begin forwarding new live notifications.",
                badgeText: "Capture Stopped",
                tone: StatusTone.Warning,
                primaryActionLabel: "Start Capture",
                primaryActionKey: "start-capture",
                isPrimaryActionEnabled: vm.CanStartCapture);
        }

        if (vm.CaptureState == CaptureEngineState.Starting)
        {
            return new OverviewHeroState(
                title: "Starting notification capture",
                subtitle: "Initializing Windows UserNotificationListener session and loading existing history without re-forwarding it.",
                badgeText: "Starting...",
                tone: StatusTone.Info,
                primaryActionLabel: "View Capture",
                primaryActionKey: "nav-capture",
                isPrimaryActionEnabled: true);
        }

        return new OverviewHeroState(
            title: anyForwardingReady ? "Synora is active and forwarding" : "Synora is monitoring",
            subtitle: "Live Windows notifications are being captured, filtered cleanly (Phone Link excluded), and delivered in real time.",
            badgeText: "Active",
            tone: StatusTone.Success,
            primaryActionLabel: "Send Test Notification",
            primaryActionKey: "send-test",
            isPrimaryActionEnabled: vm.CanSendTestNotification);
    }

    public static List<SetupGuidanceItem> BuildSetupGuidance(MainViewModel vm)
    {
        var items = new List<SetupGuidanceItem>();

        if (vm.AccessState != NotificationAccessState.AccessGranted)
        {
            items.Add(new SetupGuidanceItem(
                title: "Grant Windows Notification Access",
                description: "Windows must allow Synora to read toast notifications before live capture can run.",
                actionLabel: vm.PrimaryActionText,
                actionKey: "access",
                tone: GetAccessTone(vm.AccessState)));
        }

        if (string.IsNullOrWhiteSpace(vm.NtfyTopic))
        {
            items.Add(new SetupGuidanceItem(
                title: "Set your ntfy.sh topic",
                description: "Choose a unique topic name and subscribe to the same topic inside the ntfy app on your iPhone.",
                actionLabel: "Configure ntfy",
                actionKey: "nav-forwarding",
                tone: StatusTone.Warning));
        }
        else if (!vm.NtfyForwardingEnabled)
        {
            items.Add(new SetupGuidanceItem(
                title: "Enable live ntfy forwarding",
                description: "Turn on outbound ntfy forwarding so newly captured notifications are pushed to your iPhone.",
                actionLabel: "Open Forwarding",
                actionKey: "nav-forwarding",
                tone: StatusTone.Warning));
        }
        else if (!vm.IsDeliveryActive)
        {
            items.Add(new SetupGuidanceItem(
                title: "Resolve ntfy delivery configuration",
                description: vm.DeliveryStatusMessage,
                actionLabel: "Fix Configuration",
                actionKey: "nav-forwarding",
                tone: vm.HasDeliveryError ? StatusTone.Error : StatusTone.Warning));
        }

        if (vm.CaptureState != CaptureEngineState.Running && vm.CaptureState != CaptureEngineState.Starting)
        {
            items.Add(new SetupGuidanceItem(
                title: "Start the Capture Engine",
                description: "Capture must be running for Synora to listen for incoming Windows toast notifications.",
                actionLabel: vm.CanStartCapture ? "Start Capture" : "Open Capture",
                actionKey: vm.CanStartCapture ? "start-capture" : "nav-capture",
                tone: StatusTone.Info));
        }

        if (!vm.AutoStartCapture)
        {
            items.Add(new SetupGuidanceItem(
                title: "Optional: Enable auto-start capture",
                description: "Enable \"Automatically start notification capture\" in Settings so listening begins automatically on launch.",
                actionLabel: "Open Settings",
                actionKey: "nav-settings",
                tone: StatusTone.Neutral));
        }

        return items;
    }

    public static List<LogEntryItem> ReadRecentLogEntries(string logFilePath, int maxEntries = 200)
    {
        var entries = new List<LogEntryItem>();
        if (string.IsNullOrWhiteSpace(logFilePath) || !File.Exists(logFilePath))
        {
            return entries;
        }

        try
        {
            var allLines = new List<string>();
            using (var fs = new FileStream(logFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(fs, Encoding.UTF8))
            {
                string? line;
                while ((line = reader.ReadLine()) is not null)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        allLines.Add(line);
                    }
                }
            }

            int start = Math.Max(0, allLines.Count - maxEntries);
            for (int i = allLines.Count - 1; i >= start; i--)
            {
                entries.Add(ParseLogLine(allLines[i]));
            }
        }
        catch
        {
            // Keep UI resilient if log file is momentarily locked or inaccessible.
        }

        return entries;
    }

    private static LogEntryItem ParseLogLine(string rawLine)
    {
        Match match = LogLineRegex().Match(rawLine);
        if (!match.Success)
        {
            return new LogEntryItem(
                timestamp: "—",
                level: "INFO",
                category: "General",
                message: rawLine,
                tone: StatusTone.Neutral);
        }

        string rawTs = match.Groups["ts"].Value;
        string displayTs = rawTs;
        if (DateTimeOffset.TryParse(rawTs, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset parsedTs))
        {
            displayTs = parsedTs.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        string level = match.Groups["lvl"].Value.Trim().ToUpperInvariant();
        string category = match.Groups["cat"].Value.Trim();
        string message = match.Groups["msg"].Value.Trim();

        StatusTone tone = level switch
        {
            "ERROR" => StatusTone.Error,
            "WARN" or "WARNING" => StatusTone.Warning,
            _ => StatusTone.Info
        };

        string normalizedLevel = level == "WARNING" ? "WARN" : level;
        return new LogEntryItem(displayTs, normalizedLevel, category, message, tone);
    }

    public static string GetAppMonogram(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return "?";
        }

        string trimmed = displayName.Trim();
        foreach (char c in trimmed)
        {
            if (char.IsLetterOrDigit(c))
            {
                return char.ToUpperInvariant(c).ToString();
            }
        }

        return trimmed[0].ToString().ToUpperInvariant();
    }

    public static bool CopyTextToClipboard(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
