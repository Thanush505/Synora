using Synora.Configuration;

namespace Synora.ViewModels;

/// <summary>
/// Presentation model for a discovered Windows notification source and its per-application forwarding rule.
/// </summary>
public sealed class DiscoveredAppItemViewModel
{
    public DiscoveredAppItemViewModel(KnownNotificationApplication app, NotificationFilteringMode activeMode)
    {
        ArgumentNullException.ThrowIfNull(app);

        AppKey = app.AppKey;
        DisplayName = app.DisplayName;
        IdentifierDisplay = app.HasStableIdentifier
            ? app.AppUserModelId!
            : "No Windows AUMID (matched by display name)";
        Rule = app.Rule;
        CanReset = app.Rule != ApplicationForwardingRule.Default;
        IsAllowedRule = app.Rule == ApplicationForwardingRule.Allow;
        IsBlockedRule = app.Rule == ApplicationForwardingRule.Block;

        (WillForward, EffectiveStatusLabel) = ComputeEffectiveStatus(activeMode, app.Rule);
    }

    public string AppKey { get; }
    public string DisplayName { get; }
    public string IdentifierDisplay { get; }
    public ApplicationForwardingRule Rule { get; }
    public bool CanReset { get; }
    public bool IsAllowedRule { get; }
    public bool IsBlockedRule { get; }
    public bool WillForward { get; }
    public string EffectiveStatusLabel { get; }

    private static (bool WillForward, string Label) ComputeEffectiveStatus(
        NotificationFilteringMode mode,
        ApplicationForwardingRule rule) => mode switch
        {
            NotificationFilteringMode.AllApplications => rule switch
            {
                ApplicationForwardingRule.Allow => (true, "Allowed • Forwards"),
                ApplicationForwardingRule.Block => (true, "Blocked rule saved • Forwards (All Apps mode)"),
                _ => (true, "Default • Forwards")
            },

            NotificationFilteringMode.Allowlist => rule switch
            {
                ApplicationForwardingRule.Allow => (true, "Allowed • Forwards"),
                ApplicationForwardingRule.Block => (false, "Blocked • Filtered"),
                _ => (false, "Not in Allowlist • Filtered")
            },

            NotificationFilteringMode.Blocklist => rule switch
            {
                ApplicationForwardingRule.Block => (false, "Blocked • Filtered"),
                ApplicationForwardingRule.Allow => (true, "Allowed • Forwards"),
                _ => (true, "Default • Forwards")
            },

            _ => (false, "Filtered")
        };
}
