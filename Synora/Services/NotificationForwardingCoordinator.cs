using Synora.Configuration;
using Synora.Logging;
using Synora.Models;

namespace Synora.Services;

/// <summary>
/// Aggregate in-flight outbound delivery activity across concurrent notifications.
/// </summary>
public enum DeliveryActivityState
{
    Idle = 0,
    Delivering = 1,
    Retrying = 2
}

/// <summary>
/// Most recent terminal outcome for outbound notification delivery.
/// </summary>
public enum DeliveryTerminalOutcome
{
    None = 0,
    Succeeded = 1,
    Failed = 2,
    Canceled = 3
}

/// <summary>
/// Snapshot of outbound delivery state, aggregate in-flight activity, and session counters surfaced to UI and tray diagnostics.
/// </summary>
public sealed record DeliveryStatusSnapshot(
    bool IsForwardingEnabled,
    bool IsConfigured,
    int ForwardedCount,
    int FailedCount,
    string StatusBadgeText,
    string StatusMessage,
    bool HasError,
    DeliveryActivityState ActivityState = DeliveryActivityState.Idle,
    DeliveryTerminalOutcome LastTerminalOutcome = DeliveryTerminalOutcome.None,
    int ActiveDeliveryCount = 0,
    int ActiveRetryCount = 0);

/// <summary>
/// Event and snapshot source for outbound notification delivery status.
/// </summary>
public interface IDeliveryStatusSource
{
    event EventHandler<DeliveryStatusSnapshot>? DeliveryStatusChanged;
    DeliveryStatusSnapshot GetStatusSnapshot();
}

/// <summary>
/// Coordinates non-blocking outbound ntfy forwarding for live captured notifications,
/// maintaining aggregate delivery/retry state and clean cancellation/reservation semantics.
/// </summary>
public sealed class NotificationForwardingCoordinator : IDeliveryStatusSource, IDisposable
{
    private readonly INotificationCaptureEvents _captureService;
    private readonly ForwardingPolicy _policy;
    private readonly NtfyDeliveryService _deliveryService;
    private readonly NotificationFilteringService? _filteringService;
    private readonly INotificationDeliveryTarget? _relayTarget;
    private readonly AppLogger _logger;
    private readonly Lock _syncLock = new();
    private readonly SemaphoreSlim _concurrencyGate = new(4, 4);
    private readonly CancellationTokenSource _disposeCts = new();

    private NtfySettings _currentSettings;
    private string? _currentBearerToken;
    private int _forwardedCount;
    private int _failedCount;
    private int _activeDeliveringCount;
    private int _activeRetryingCount;
    private DeliveryTerminalOutcome _lastTerminalOutcome;
    private string _lastOutcomeMessage;
    private bool _lastOutcomeError;
    private bool _isDisposed;

    public NotificationForwardingCoordinator(
        INotificationCaptureEvents captureService,
        ForwardingPolicy policy,
        NtfyDeliveryService deliveryService,
        NtfySettings initialSettings,
        AppLogger logger,
        string? initialBearerToken = null,
        NotificationFilteringService? filteringService = null,
        INotificationDeliveryTarget? relayTarget = null)
    {
        _captureService = captureService ?? throw new ArgumentNullException(nameof(captureService));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _deliveryService = deliveryService ?? throw new ArgumentNullException(nameof(deliveryService));
        _currentSettings = initialSettings ?? throw new ArgumentNullException(nameof(initialSettings));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _currentBearerToken = _currentSettings.AuthMode == NtfyAuthMode.BearerToken ? initialBearerToken : null;
        _filteringService = filteringService;
        _relayTarget = relayTarget;

        _lastOutcomeMessage = BuildIdleStatusMessage(_currentSettings, HasResolvedTokenLocked());
        _captureService.NotificationCaptured += OnNotificationCaptured;
    }

    public event EventHandler<DeliveryStatusSnapshot>? DeliveryStatusChanged;

    public DeliveryStatusSnapshot GetStatusSnapshot()
    {
        lock (_syncLock)
        {
            return CreateSnapshotLocked();
        }
    }

    public void UpdateSettings(NtfySettings settings, string? bearerToken = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_syncLock)
        {
            _currentSettings = settings;
            _currentBearerToken = settings.AuthMode == NtfyAuthMode.BearerToken ? bearerToken : null;
            _lastOutcomeError = false;
            if (_lastTerminalOutcome == DeliveryTerminalOutcome.Failed)
            {
                _lastTerminalOutcome = DeliveryTerminalOutcome.None;
            }

            _lastOutcomeMessage = BuildIdleStatusMessage(settings, HasResolvedTokenLocked());
        }

        EmitStatusChanged();
    }

    public async Task<NtfyDeliveryResult> SendTestNotificationAsync(
        NtfySettings candidateSettings,
        string? candidateBearerToken = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidateSettings);

        string? tokenToUse = null;
        if (candidateSettings.AuthMode == NtfyAuthMode.BearerToken)
        {
            if (!string.IsNullOrWhiteSpace(candidateBearerToken))
            {
                tokenToUse = candidateBearerToken;
            }
            else if (candidateSettings.HasStoredToken)
            {
                lock (_syncLock)
                {
                    tokenToUse = _currentBearerToken;
                }
            }
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, cancellationToken);
        NtfyDeliveryResult result = await _deliveryService.SendTestNotificationAsync(
            candidateSettings,
            tokenToUse,
            linkedCts.Token);

        if (!result.IsCanceled)
        {
            lock (_syncLock)
            {
                _lastOutcomeError = !result.Success;
                _lastOutcomeMessage = result.Success
                    ? $"Test notification delivered ({result.HttpStatusCode})."
                    : result.Message;
            }

            EmitStatusChanged();
        }

        return result;
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _currentBearerToken = null;
        }

        _captureService.NotificationCaptured -= OnNotificationCaptured;
        _disposeCts.Cancel();
        _disposeCts.Dispose();
        _concurrencyGate.Dispose();
        _deliveryService.Dispose();
        _logger.Info("Delivery", "NotificationForwardingCoordinator disposed.");
    }

    private void OnNotificationCaptured(object? sender, CapturedNotification notification)
    {
        // Dispatch asynchronously so UserNotificationListener callbacks and UI updates are never blocked.
        _ = ProcessCapturedInternalAsync(notification, CancellationToken.None);
    }

    /// <summary>
    /// Internal awaitable entry point for deterministic lifecycle testing.
    /// </summary>
    internal async Task ProcessCapturedInternalAsync(
        CapturedNotification notification,
        CancellationToken externalCancellationToken = default)
    {
        // Discover application sources independently of forwarding enablement, filtering, or delivery outcomes.
        _filteringService?.ObserveApplication(notification);

        NtfySettings settingsSnapshot;
        string? tokenSnapshot;
        bool hasResolvedToken;

        lock (_syncLock)
        {
            if (_isDisposed)
            {
                return;
            }

            settingsSnapshot = _currentSettings;
            tokenSnapshot = _currentBearerToken;
            hasResolvedToken = HasResolvedTokenLocked();
        }

        ForwardingDecision decision = _policy.TryReserveForForwarding(
            notification,
            settingsSnapshot,
            hasResolvedToken,
            _filteringService);

        bool relayEligible = _relayTarget is not null
            && _relayTarget.ValidateConfiguration().IsValid
            && notification.Origin == NotificationCaptureOrigin.LiveEvent
            && !NotificationExclusionPolicy.IsExcluded(notification)
            && notification.HasContent
            && !string.IsNullOrWhiteSpace(notification.NormalizedId)
            && (_filteringService is null || _filteringService.Evaluate(notification).ShouldForward);

        if (!decision.ShouldForward && !relayEligible)
        {
            if (decision.Kind == ForwardingDecisionKind.RejectFiltered)
            {
                _logger.Info("Delivery", $"Filtered notification {notification.NormalizedId}: {decision.Reason}");
            }
            else if (decision.Kind is ForwardingDecisionKind.RejectDuplicate or ForwardingDecisionKind.RejectNotConfigured)
            {
                _logger.Info("Delivery", $"Skipped notification {notification.NormalizedId}: {decision.Kind}.");
            }

            return;
        }

        // If ntfy is disabled/unconfigured and only Relay forwarding is active, reserve NormalizedId to prevent duplicate Relay sends.
        bool reservedForRelayOnly = false;
        if (!decision.ShouldForward && relayEligible)
        {
            if (!_policy.TryReserveId(notification.NormalizedId))
            {
                _logger.Info("Delivery", $"Skipped duplicate Relay notification {notification.NormalizedId}.");
                return;
            }

            reservedForRelayOnly = true;
        }

        bool gateAcquired = false;
        bool markedDelivering = false;
        bool markedRetrying = false;

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, externalCancellationToken);
        CancellationToken effectiveToken = linkedCts.Token;

        try
        {
            await _concurrencyGate.WaitAsync(effectiveToken);
            gateAcquired = true;

            lock (_syncLock)
            {
                if (_isDisposed)
                {
                    _policy.ReleaseOnFailure(notification.NormalizedId);
                    return;
                }

                _activeDeliveringCount++;
                markedDelivering = true;
            }

            EmitStatusChanged();

            void HandleRetryScheduled(int nextAttempt, int maxAttempts, TimeSpan delay)
            {
                bool shouldEmit = false;
                lock (_syncLock)
                {
                    if (!_isDisposed && !markedRetrying)
                    {
                        markedRetrying = true;
                        _activeRetryingCount++;
                        string targetLabel = decision.ShouldForward ? "ntfy" : "Relay";
                        _lastOutcomeMessage = $"Temporary {targetLabel} issue — retrying delivery (attempt {nextAttempt}/{maxAttempts})...";
                        shouldEmit = true;
                    }
                }

                if (shouldEmit)
                {
                    EmitStatusChanged();
                }
            }

            NtfyDeliveryResult result = decision.ShouldForward
                ? await _deliveryService.SendNotificationAsync(
                    notification,
                    settingsSnapshot,
                    tokenSnapshot,
                    effectiveToken,
                    HandleRetryScheduled)
                : new NtfyDeliveryResult(false, null, "ntfy forwarding disabled.", false, NtfyFailureKind.None, 0);

            DeliveryTargetResult? relayResult = null;
            if (relayEligible && _relayTarget is not null && !effectiveToken.IsCancellationRequested)
            {
                relayResult = await _relayTarget.DeliverAsync(notification, effectiveToken, HandleRetryScheduled);
            }

            bool anySuccess = (decision.ShouldForward && result.Success) || (relayResult?.Success == true);
            bool anyCanceled = (decision.ShouldForward && result.IsCanceled) || (relayResult?.IsCanceled == true);
            bool anyFailure = (decision.ShouldForward && !result.Success && !result.IsCanceled)
                || (relayResult is { Success: false, IsCanceled: false });

            lock (_syncLock)
            {
                DecrementInFlightLocked(ref markedDelivering, ref markedRetrying);

                if (anySuccess && !anyFailure)
                {
                    _forwardedCount++;
                    _lastOutcomeError = false;
                    _lastTerminalOutcome = DeliveryTerminalOutcome.Succeeded;
                    int? statusCode = decision.ShouldForward ? result.HttpStatusCode : relayResult?.HttpStatusCode;
                    _lastOutcomeMessage = $"Last live notification delivered (HTTP {statusCode}) at {DateTimeOffset.Now:HH:mm:ss}.";
                }
                else if (anyCanceled && !anyFailure)
                {
                    if (decision.ShouldForward || reservedForRelayOnly) _policy.ReleaseOnFailure(notification.NormalizedId);
                    _lastTerminalOutcome = DeliveryTerminalOutcome.Canceled;
                    if (!_lastOutcomeError)
                    {
                        _lastOutcomeMessage = BuildIdleStatusMessage(_currentSettings, HasResolvedTokenLocked());
                    }
                }
                else
                {
                    if ((decision.ShouldForward && !result.Success) || (reservedForRelayOnly && relayResult?.Success != true))
                    {
                        _policy.ReleaseOnFailure(notification.NormalizedId);
                    }

                    _failedCount++;
                    _lastOutcomeError = true;
                    _lastTerminalOutcome = DeliveryTerminalOutcome.Failed;
                    _lastOutcomeMessage = (decision.ShouldForward && !result.Success)
                        ? result.Message
                        : (relayResult?.Message ?? "Outbound delivery failed.");
                }
            }

            EmitStatusChanged();
        }
        catch (OperationCanceledException) when (effectiveToken.IsCancellationRequested || _isDisposed)
        {
            _policy.ReleaseOnFailure(notification.NormalizedId);
            lock (_syncLock)
            {
                DecrementInFlightLocked(ref markedDelivering, ref markedRetrying);
                _lastTerminalOutcome = DeliveryTerminalOutcome.Canceled;
                if (!_lastOutcomeError)
                {
                    _lastOutcomeMessage = BuildIdleStatusMessage(_currentSettings, HasResolvedTokenLocked());
                }
            }

            EmitStatusChanged();
        }
        catch (Exception ex)
        {
            _policy.ReleaseOnFailure(notification.NormalizedId);
            _logger.Error("Delivery", $"Unhandled error forwarding notification {notification.NormalizedId}.", ex);
            lock (_syncLock)
            {
                DecrementInFlightLocked(ref markedDelivering, ref markedRetrying);
                _failedCount++;
                _lastOutcomeError = true;
                _lastTerminalOutcome = DeliveryTerminalOutcome.Failed;
                _lastOutcomeMessage = $"Unexpected forwarding error ({ex.GetType().Name}).";
            }

            EmitStatusChanged();
        }
        finally
        {
            if (markedDelivering || markedRetrying)
            {
                lock (_syncLock)
                {
                    DecrementInFlightLocked(ref markedDelivering, ref markedRetrying);
                }
            }

            if (gateAcquired)
            {
                try
                {
                    _concurrencyGate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Ignore release races during shutdown.
                }
            }
        }
    }

    private void DecrementInFlightLocked(ref bool markedDelivering, ref bool markedRetrying)
    {
        if (markedRetrying)
        {
            _activeRetryingCount = Math.Max(0, _activeRetryingCount - 1);
            markedRetrying = false;
        }

        if (markedDelivering)
        {
            _activeDeliveringCount = Math.Max(0, _activeDeliveringCount - 1);
            markedDelivering = false;
        }
    }

    private bool HasResolvedTokenLocked() =>
        _currentSettings.AuthMode != NtfyAuthMode.BearerToken || !string.IsNullOrWhiteSpace(_currentBearerToken);

    private DeliveryStatusSnapshot CreateSnapshotLocked()
    {
        bool ntfyConfigured = _currentSettings.TryValidateForDelivery(HasResolvedTokenLocked(), out _);
        bool relayReady = _relayTarget?.ValidateConfiguration().IsValid == true;
        bool isForwardingEnabled = _currentSettings.IsForwardingEnabled || relayReady;
        bool isConfigured = (_currentSettings.IsForwardingEnabled && ntfyConfigured) || relayReady;
        DeliveryActivityState activity = _activeRetryingCount > 0
            ? DeliveryActivityState.Retrying
            : _activeDeliveringCount > 0
                ? DeliveryActivityState.Delivering
                : DeliveryActivityState.Idle;

        string badge = activity == DeliveryActivityState.Retrying ? "Retrying" :
            _lastOutcomeError ? "Delivery Error" :
            !isForwardingEnabled ? "Disabled" :
            isConfigured ? "Active" : "Needs Config";

        return new DeliveryStatusSnapshot(
            IsForwardingEnabled: isForwardingEnabled,
            IsConfigured: isConfigured,
            ForwardedCount: _forwardedCount,
            FailedCount: _failedCount,
            StatusBadgeText: badge,
            StatusMessage: _lastOutcomeMessage,
            HasError: _lastOutcomeError,
            ActivityState: activity,
            LastTerminalOutcome: _lastTerminalOutcome,
            ActiveDeliveryCount: _activeDeliveringCount,
            ActiveRetryCount: _activeRetryingCount);
    }

    private void EmitStatusChanged()
    {
        DeliveryStatusSnapshot snapshot;
        lock (_syncLock)
        {
            if (_isDisposed)
            {
                return;
            }

            snapshot = CreateSnapshotLocked();
        }

        DeliveryStatusChanged?.Invoke(this, snapshot);
    }

    private static string BuildIdleStatusMessage(NtfySettings settings, bool hasResolvedToken)
    {
        if (!settings.IsForwardingEnabled)
        {
            return "Outbound forwarding is disabled. Configure your ntfy topic and enable forwarding when ready.";
        }

        return settings.TryValidateForDelivery(hasResolvedToken, out string? error)
            ? settings.AuthMode == NtfyAuthMode.BearerToken
                ? "Forwarding active with Bearer Token authentication — newly captured live notifications will be delivered via ntfy."
                : "Forwarding active — newly captured live notifications will be delivered via ntfy."
            : error ?? "Configure a valid ntfy server URL, topic, and credentials.";
    }
}
