using Synora.Configuration;
using Synora.Models;

namespace Synora.Services;

/// <summary>
/// Reasons why a captured notification is accepted or rejected for outbound forwarding.
/// </summary>
public enum ForwardingDecisionKind
{
    Allow,
    RejectDisabled,
    RejectNotConfigured,
    RejectInitialRetrieval,
    RejectExcludedSource,
    RejectEmptyOrInvalid,
    RejectFiltered,
    RejectDuplicate
}

/// <summary>
/// Result of evaluating a notification against Synora's outbound forwarding policy.
/// </summary>
public sealed record ForwardingDecision(
    ForwardingDecisionKind Kind,
    bool ShouldForward,
    string Reason);

/// <summary>
/// Centralized outbound forwarding policy enforcing live-only delivery, exclusions, configuration checks, and deduplication.
/// </summary>
public sealed class ForwardingPolicy
{
    private const int MaxTrackedForwardedIds = 2000;

    private readonly Lock _syncLock = new();
    private readonly HashSet<string> _sentOrInFlightIds = new(StringComparer.Ordinal);
    private readonly Queue<string> _sentOrder = new();

    /// <summary>
    /// Evaluates whether a notification should be forwarded and atomically reserves its NormalizedId to prevent duplicate sends.
    /// </summary>
    public ForwardingDecision TryReserveForForwarding(
        CapturedNotification? notification,
        NtfySettings settings,
        bool? hasResolvedToken = null,
        INotificationFilterEvaluator? filterEvaluator = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.IsForwardingEnabled)
        {
            return new ForwardingDecision(
                ForwardingDecisionKind.RejectDisabled,
                false,
                "Outbound forwarding is disabled.");
        }

        bool tokenAvailable = hasResolvedToken ?? settings.HasStoredToken;
        if (!settings.TryValidateForDelivery(tokenAvailable, out string? configError))
        {
            return new ForwardingDecision(
                ForwardingDecisionKind.RejectNotConfigured,
                false,
                configError ?? "ntfy configuration is incomplete or invalid.");
        }

        if (notification is null)
        {
            return new ForwardingDecision(
                ForwardingDecisionKind.RejectEmptyOrInvalid,
                false,
                "Notification was null.");
        }

        if (notification.Origin != NotificationCaptureOrigin.LiveEvent)
        {
            return new ForwardingDecision(
                ForwardingDecisionKind.RejectInitialRetrieval,
                false,
                "Initial retrieval notifications from Action Center are never forwarded.");
        }

        if (NotificationExclusionPolicy.IsExcluded(notification))
        {
            return new ForwardingDecision(
                ForwardingDecisionKind.RejectExcludedSource,
                false,
                "Notification originated from an excluded source.");
        }

        if (!notification.HasContent || string.IsNullOrWhiteSpace(notification.NormalizedId))
        {
            return new ForwardingDecision(
                ForwardingDecisionKind.RejectEmptyOrInvalid,
                false,
                "Notification has no forwardable title/body content or identifier.");
        }

        if (filterEvaluator is not null)
        {
            NotificationFilterDecision filterDecision;
            try
            {
                filterDecision = filterEvaluator.Evaluate(notification);
            }
            catch
            {
                return new ForwardingDecision(
                    ForwardingDecisionKind.RejectFiltered,
                    false,
                    "Notification filtering encountered an error; rejected safely.");
            }

            if (!filterDecision.ShouldForward)
            {
                return new ForwardingDecision(
                    ForwardingDecisionKind.RejectFiltered,
                    false,
                    filterDecision.Reason);
            }
        }

        lock (_syncLock)
        {
            if (!TryReserveIdCoreLocked(notification.NormalizedId))
            {
                return new ForwardingDecision(
                    ForwardingDecisionKind.RejectDuplicate,
                    false,
                    "Notification was already forwarded or is currently in flight.");
            }
        }

        return new ForwardingDecision(
            ForwardingDecisionKind.Allow,
            true,
            "Notification eligible for live forwarding.");
    }

    /// <summary>
    /// Atomically reserves a notification NormalizedId for non-ntfy outbound targets (such as Relay-only forwarding)
    /// when ntfy forwarding itself is disabled.
    /// </summary>
    public bool TryReserveId(string? normalizedId)
    {
        if (string.IsNullOrWhiteSpace(normalizedId))
        {
            return false;
        }

        lock (_syncLock)
        {
            return TryReserveIdCoreLocked(normalizedId);
        }
    }

    private bool TryReserveIdCoreLocked(string normalizedId)
    {
        if (!_sentOrInFlightIds.Add(normalizedId))
        {
            return false;
        }

        _sentOrder.Enqueue(normalizedId);
        while (_sentOrder.Count > MaxTrackedForwardedIds)
        {
            string oldest = _sentOrder.Dequeue();
            _sentOrInFlightIds.Remove(oldest);
        }

        return true;
    }

    /// <summary>
    /// Releases an in-flight reservation when delivery fails so failed deliveries are not marked as completed.
    /// </summary>
    public void ReleaseOnFailure(string? normalizedId)
    {
        if (string.IsNullOrWhiteSpace(normalizedId))
        {
            return;
        }

        lock (_syncLock)
        {
            _sentOrInFlightIds.Remove(normalizedId);
        }
    }
}
