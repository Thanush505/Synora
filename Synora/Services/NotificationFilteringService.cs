using Synora.Configuration;
using Synora.Logging;
using Synora.Models;

namespace Synora.Services;

/// <summary>
/// Result of evaluating a notification against the centralized per-application filtering rules.
/// </summary>
public sealed record NotificationFilterDecision(
    bool ShouldForward,
    NotificationFilteringMode ActiveMode,
    string? ResolvedAppKey,
    ApplicationForwardingRule EffectiveRule,
    string Reason);

/// <summary>
/// Evaluates whether a captured notification is permitted by per-application filtering rules.
/// </summary>
public interface INotificationFilterEvaluator
{
    NotificationFilterDecision Evaluate(CapturedNotification? notification);
}

/// <summary>
/// Centralized service for application identity resolution, notification source discovery,
/// and per-application forwarding filtering (AllApplications, Allowlist, Blocklist).
/// </summary>
public sealed class NotificationFilteringService : INotificationFilterEvaluator
{
    private const string DisplayNameKeyPrefix = "display:";

    private readonly NotificationFilterSettingsStore _store;
    private readonly AppLogger _logger;
    private readonly Lock _syncLock = new();
    private readonly Dictionary<string, KnownNotificationApplication> _appsByKey = new(StringComparer.OrdinalIgnoreCase);

    private NotificationFilteringMode _mode;

    public NotificationFilteringService(
        NotificationFilterSettingsStore store,
        AppLogger logger,
        NotificationFilterSettings? initialSettings = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        NotificationFilterSettings loaded = initialSettings ?? _store.Load();
        _mode = loaded.Mode;
        foreach (KnownNotificationApplication app in loaded.Applications)
        {
            if (!string.IsNullOrWhiteSpace(app.AppKey)
                && !NotificationExclusionPolicy.IsExcludedSource(app.AppUserModelId, app.DisplayName))
            {
                _appsByKey[app.AppKey.Trim()] = app;
            }
        }
    }

    public event EventHandler<NotificationFilterSettings>? SettingsChanged;

    public NotificationFilterSettings GetSnapshot()
    {
        lock (_syncLock)
        {
            return CreateSnapshotLocked();
        }
    }

    /// <summary>
    /// Resolves a stable, normalized application key from a captured notification.
    /// Prefers Windows AUMID; falls back to display-name key only when AUMID is unavailable.
    /// Never uses notification title or body.
    /// </summary>
    public static string? ResolveAppKey(CapturedNotification? notification)
    {
        if (notification is null)
        {
            return null;
        }

        return ResolveAppKey(notification.AppUserModelId, notification.AppDisplayName);
    }

    public static string? ResolveAppKey(string? appUserModelId, string? appDisplayName)
    {
        if (!string.IsNullOrWhiteSpace(appUserModelId))
        {
            return appUserModelId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(appDisplayName))
        {
            return $"{DisplayNameKeyPrefix}{appDisplayName.Trim()}";
        }

        return null;
    }

    /// <summary>
    /// Discovers or updates a notification source application without storing any notification title or body.
    /// Works independently of forwarding state, filtering outcome, or delivery success.
    /// </summary>
    public bool ObserveApplication(CapturedNotification? notification)
    {
        if (notification is null || NotificationExclusionPolicy.IsExcluded(notification))
        {
            return false;
        }

        string? appKey = ResolveAppKey(notification);
        if (string.IsNullOrWhiteSpace(appKey))
        {
            return false;
        }

        string? trimmedAumid = string.IsNullOrWhiteSpace(notification.AppUserModelId)
            ? null
            : notification.AppUserModelId.Trim();
        string resolvedDisplayName = !string.IsNullOrWhiteSpace(notification.AppDisplayName)
            ? notification.AppDisplayName.Trim()
            : (trimmedAumid ?? "Unknown application");

        bool metadataChanged = false;
        NotificationFilterSettings? snapshotToPublish = null;

        lock (_syncLock)
        {
            if (!_appsByKey.TryGetValue(appKey, out KnownNotificationApplication? existing))
            {
                var discovered = new KnownNotificationApplication(
                    AppKey: appKey,
                    AppUserModelId: trimmedAumid,
                    DisplayName: resolvedDisplayName,
                    Rule: ApplicationForwardingRule.Default,
                    LastSeenUtc: notification.CapturedAtUtc);

                _appsByKey[appKey] = discovered;
                metadataChanged = true;
                snapshotToPublish = CreateSnapshotLocked();
                _logger.Info("Filtering", $"Discovered notification source app: AppKey='{appKey}', HasAumid={trimmedAumid is not null}.");
            }
            else
            {
                // Update display name if Windows now provides a cleaner/updated display name, keeping AppKey and Rule stable.
                bool shouldUpdateDisplayName = !string.IsNullOrWhiteSpace(notification.AppDisplayName)
                    && !string.Equals(existing.DisplayName, resolvedDisplayName, StringComparison.Ordinal);
                bool shouldUpdateAumid = existing.AppUserModelId is null && trimmedAumid is not null;

                if (shouldUpdateDisplayName || shouldUpdateAumid)
                {
                    _appsByKey[appKey] = existing with
                    {
                        AppUserModelId = existing.AppUserModelId ?? trimmedAumid,
                        DisplayName = shouldUpdateDisplayName ? resolvedDisplayName : existing.DisplayName,
                        LastSeenUtc = notification.CapturedAtUtc
                    };
                    metadataChanged = true;
                    snapshotToPublish = CreateSnapshotLocked();
                }
                else
                {
                    _appsByKey[appKey] = existing with { LastSeenUtc = notification.CapturedAtUtc };
                }
            }
        }

        if (metadataChanged && snapshotToPublish is not null)
        {
            _store.Save(snapshotToPublish, out _);
            SettingsChanged?.Invoke(this, snapshotToPublish);
        }

        return metadataChanged;
    }

    /// <summary>
    /// Evaluates whether a captured notification is permitted to forward under the active filtering mode and rules.
    /// Fails closed (returns ShouldForward=false) on any unexpected error.
    /// </summary>
    public NotificationFilterDecision Evaluate(CapturedNotification? notification)
    {
        try
        {
            if (notification is null)
            {
                return new NotificationFilterDecision(
                    false,
                    GetCurrentMode(),
                    null,
                    ApplicationForwardingRule.Default,
                    "Notification was null.");
            }

            // Phone Link exclusion applies independently of filtering mode or per-app rules.
            if (NotificationExclusionPolicy.IsExcluded(notification))
            {
                return new NotificationFilterDecision(
                    false,
                    GetCurrentMode(),
                    ResolveAppKey(notification),
                    ApplicationForwardingRule.Block,
                    "Phone Link notifications are always excluded.");
            }

            string? appKey = ResolveAppKey(notification);

            NotificationFilteringMode activeMode;
            ApplicationForwardingRule rule = ApplicationForwardingRule.Default;

            lock (_syncLock)
            {
                activeMode = _mode;
                if (appKey is not null && _appsByKey.TryGetValue(appKey, out KnownNotificationApplication? known))
                {
                    rule = known.Rule;
                }
            }

            return activeMode switch
            {
                NotificationFilteringMode.AllApplications => new NotificationFilterDecision(
                    true,
                    activeMode,
                    appKey,
                    rule,
                    "All applications mode permits forwarding."),

                NotificationFilteringMode.Allowlist => EvaluateAllowlist(appKey, rule),

                NotificationFilteringMode.Blocklist => EvaluateBlocklist(appKey, rule),

                _ => new NotificationFilterDecision(
                    false,
                    activeMode,
                    appKey,
                    rule,
                    "Unknown filtering mode; failing closed.")
            };
        }
        catch (Exception ex)
        {
            _logger.Error("Filtering", "Unexpected error evaluating notification filter; failing closed.", ex);
            return new NotificationFilterDecision(
                false,
                NotificationFilteringMode.Allowlist,
                null,
                ApplicationForwardingRule.Default,
                "Filtering error; blocked safely.");
        }
    }

    public bool SetMode(NotificationFilteringMode mode, out string? errorMessage)
    {
        if (!Enum.IsDefined(mode))
        {
            errorMessage = "Invalid notification filtering mode.";
            return false;
        }

        NotificationFilterSettings snapshot;
        lock (_syncLock)
        {
            if (_mode == mode)
            {
                errorMessage = null;
                return true;
            }

            _mode = mode;
            snapshot = CreateSnapshotLocked();
        }

        bool saved = _store.Save(snapshot, out errorMessage);
        _logger.Info("Filtering", $"Filtering mode changed to {mode}.");
        SettingsChanged?.Invoke(this, snapshot);
        return saved;
    }

    public bool SetApplicationRule(string appKey, ApplicationForwardingRule rule, out string? errorMessage) =>
        SetApplicationRule(appKey, rule, out errorMessage, out _);

    public bool SetApplicationRule(
        string appKey,
        ApplicationForwardingRule rule,
        out string? errorMessage,
        out bool switchedToBlocklist)
    {
        switchedToBlocklist = false;

        if (string.IsNullOrWhiteSpace(appKey))
        {
            errorMessage = "Application identifier is required.";
            return false;
        }

        if (!Enum.IsDefined(rule))
        {
            errorMessage = "Invalid application forwarding rule.";
            return false;
        }

        string normalizedKey = appKey.Trim();
        NotificationFilterSettings snapshot;

        lock (_syncLock)
        {
            if (!_appsByKey.TryGetValue(normalizedKey, out KnownNotificationApplication? existing))
            {
                errorMessage = "Application is not in the discovered applications list.";
                return false;
            }

            bool autoSwitchToBlocklist = _mode == NotificationFilteringMode.AllApplications
                && rule == ApplicationForwardingRule.Block;

            if (existing.Rule == rule && !autoSwitchToBlocklist)
            {
                errorMessage = null;
                return true;
            }

            _appsByKey[normalizedKey] = existing with { Rule = rule };

            if (autoSwitchToBlocklist)
            {
                _mode = NotificationFilteringMode.Blocklist;
                switchedToBlocklist = true;
            }

            snapshot = CreateSnapshotLocked();
        }

        bool saved = _store.Save(snapshot, out errorMessage);
        if (switchedToBlocklist)
        {
            _logger.Info(
                "Filtering",
                $"Updated rule for AppKey='{normalizedKey}' to {rule} and automatically switched FilteringMode from AllApplications to Blocklist.");
        }
        else
        {
            _logger.Info("Filtering", $"Updated rule for AppKey='{normalizedKey}' to {rule}.");
        }

        SettingsChanged?.Invoke(this, snapshot);
        return saved;
    }

    public bool ResetApplicationRule(string appKey, out string? errorMessage) =>
        SetApplicationRule(appKey, ApplicationForwardingRule.Default, out errorMessage);

    private NotificationFilteringMode GetCurrentMode()
    {
        lock (_syncLock)
        {
            return _mode;
        }
    }

    private static NotificationFilterDecision EvaluateAllowlist(string? appKey, ApplicationForwardingRule rule)
    {
        if (string.IsNullOrWhiteSpace(appKey))
        {
            return new NotificationFilterDecision(
                false,
                NotificationFilteringMode.Allowlist,
                null,
                ApplicationForwardingRule.Default,
                "Unidentified applications cannot bypass Allowlist mode.");
        }

        if (rule == ApplicationForwardingRule.Allow)
        {
            return new NotificationFilterDecision(
                true,
                NotificationFilteringMode.Allowlist,
                appKey,
                rule,
                "Application is explicitly allowed in Allowlist mode.");
        }

        return new NotificationFilterDecision(
            false,
            NotificationFilteringMode.Allowlist,
            appKey,
            rule,
            "Application is not in the Allowlist.");
    }

    private static NotificationFilterDecision EvaluateBlocklist(string? appKey, ApplicationForwardingRule rule)
    {
        if (string.IsNullOrWhiteSpace(appKey))
        {
            // Documented policy: in Blocklist mode, notifications without an app identity cannot match a block rule and are permitted.
            return new NotificationFilterDecision(
                true,
                NotificationFilteringMode.Blocklist,
                null,
                ApplicationForwardingRule.Default,
                "Unidentified application permitted under Blocklist mode.");
        }

        if (rule == ApplicationForwardingRule.Block)
        {
            return new NotificationFilterDecision(
                false,
                NotificationFilteringMode.Blocklist,
                appKey,
                rule,
                "Application is explicitly blocked in Blocklist mode.");
        }

        return new NotificationFilterDecision(
            true,
            NotificationFilteringMode.Blocklist,
            appKey,
            rule,
            "Application is not blocked in Blocklist mode.");
    }

    private NotificationFilterSettings CreateSnapshotLocked()
    {
        List<KnownNotificationApplication> apps = _appsByKey.Values
            .OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.AppKey, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new NotificationFilterSettings(_mode, apps);
    }
}
