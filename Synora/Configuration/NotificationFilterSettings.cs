using System.Text.Json.Serialization;

namespace Synora.Configuration;

/// <summary>
/// Controls how Synora filters eligible live notifications by source application before outbound delivery.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NotificationFilteringMode
{
    /// <summary>All eligible applications forward (Phone Link remains excluded).</summary>
    AllApplications = 0,

    /// <summary>Only applications explicitly marked Allow may forward.</summary>
    Allowlist = 1,

    /// <summary>All eligible applications forward except those explicitly marked Block.</summary>
    Blocklist = 2
}

/// <summary>
/// Per-application forwarding rule override.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ApplicationForwardingRule
{
    /// <summary>No explicit override; follows the active filtering mode default.</summary>
    Default = 0,

    /// <summary>Explicitly allowed (permits forwarding in Allowlist mode).</summary>
    Allow = 1,

    /// <summary>Explicitly blocked (prevents forwarding in Blocklist mode).</summary>
    Block = 2
}

/// <summary>
/// Lightweight, privacy-safe record of a Windows application discovered via captured notifications.
/// Never stores notification titles, bodies, or sensitive content.
/// </summary>
public sealed record KnownNotificationApplication(
    string AppKey,
    string? AppUserModelId,
    string DisplayName,
    ApplicationForwardingRule Rule = ApplicationForwardingRule.Default,
    DateTimeOffset? LastSeenUtc = null)
{
    public bool HasStableIdentifier => !string.IsNullOrWhiteSpace(AppUserModelId);
}

/// <summary>
/// Non-secret persisted configuration for notification filtering mode and per-application rules.
/// </summary>
public sealed record NotificationFilterSettings(
    NotificationFilteringMode Mode,
    IReadOnlyList<KnownNotificationApplication> Applications)
{
    public static NotificationFilterSettings Default => new(
        NotificationFilteringMode.AllApplications,
        Array.Empty<KnownNotificationApplication>());
}
