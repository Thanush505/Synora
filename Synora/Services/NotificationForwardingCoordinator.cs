using System.Threading.Channels;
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
/// Snapshot of outbound delivery state, aggregate in-flight activity, queue depth, and session counters surfaced to UI and tray diagnostics.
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
    int ActiveRetryCount = 0,
    int QueuedCount = 0);

/// <summary>
/// Event and snapshot source for outbound notification delivery status.
/// </summary>
public interface IDeliveryStatusSource
{
    event EventHandler<DeliveryStatusSnapshot>? DeliveryStatusChanged;
    DeliveryStatusSnapshot GetStatusSnapshot();
}

/// <summary>
/// Coordinates reliable, non-blocking outbound ntfy (and optional Relay) forwarding for live captured
/// and live-updated notifications using a bounded FIFO queue, bounded concurrency, and full lifecycle logging.
/// </summary>
public sealed class NotificationForwardingCoordinator : IDeliveryStatusSource, IDisposable
{
    public const int DefaultQueueCapacity = 256;
    public const int DefaultMaxConcurrency = 4;

    private readonly INotificationCaptureEvents _captureService;
    private readonly INotificationUpdateEvents? _updateEvents;
    private readonly ForwardingPolicy _policy;
    private readonly NtfyDeliveryService _deliveryService;
    private readonly NotificationFilteringService? _filteringService;
    private readonly INotificationDeliveryTarget? _relayTarget;
    private readonly AppLogger _logger;
    private readonly Lock _syncLock = new();
    private readonly SemaphoreSlim _concurrencyGate;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly Channel<QueuedNotificationWork> _workChannel;
    private readonly int _queueCapacity;
    private readonly Task _queueProcessorTask;

    private NtfySettings _currentSettings;
    private string? _currentBearerToken;
    private int _forwardedCount;
    private int _failedCount;
    private int _queuedCount;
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
        INotificationDeliveryTarget? relayTarget = null,
        int queueCapacity = DefaultQueueCapacity,
        int maxConcurrency = DefaultMaxConcurrency)
    {
        _captureService = captureService ?? throw new ArgumentNullException(nameof(captureService));
        _updateEvents = captureService as INotificationUpdateEvents;
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _deliveryService = deliveryService ?? throw new ArgumentNullException(nameof(deliveryService));
        _currentSettings = initialSettings ?? throw new ArgumentNullException(nameof(initialSettings));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _currentBearerToken = _currentSettings.AuthMode == NtfyAuthMode.BearerToken ? initialBearerToken : null;
        _filteringService = filteringService;
        _relayTarget = relayTarget;

        _queueCapacity = Math.Max(1, queueCapacity);
        int effectiveConcurrency = Math.Max(1, maxConcurrency);
        _concurrencyGate = new SemaphoreSlim(effectiveConcurrency, effectiveConcurrency);
        _workChannel = Channel.CreateBounded<QueuedNotificationWork>(new BoundedChannelOptions(_queueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });

        _lastOutcomeMessage = BuildIdleStatusMessage(_currentSettings, HasResolvedTokenLocked());
        _captureService.NotificationCaptured += OnNotificationCaptured;
        if (_updateEvents is not null)
        {
            _updateEvents.NotificationUpdated += OnNotificationUpdated;
        }

        _queueProcessorTask = Task.Run(RunQueueDispatcherAsync);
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
        if (_updateEvents is not null)
        {
            _updateEvents.NotificationUpdated -= OnNotificationUpdated;
        }

        _workChannel.Writer.TryComplete();
        _disposeCts.Cancel();

        int canceledQueued = 0;
        while (_workChannel.Reader.TryRead(out QueuedNotificationWork? pending))
        {
            canceledQueued++;
            if (pending.Decision.ShouldForward || pending.ReservedForRelayOnly)
            {
                _policy.ReleaseOnFailure(pending.Notification);
            }

            pending.Completion?.TrySetResult();
        }

        lock (_syncLock)
        {
            _queuedCount = 0;
        }

        if (canceledQueued > 0)
        {
            _logger.Warning("Delivery", $"Canceled {canceledQueued} queued notification(s) during coordinator shutdown.");
        }

        try
        {
            _queueProcessorTask.Wait(TimeSpan.FromMilliseconds(250));
        }
        catch
        {
            // Ignore shutdown cancellation/timeout races.
        }

        _disposeCts.Dispose();
        _concurrencyGate.Dispose();
        _deliveryService.Dispose();
        _logger.Info("Delivery", "NotificationForwardingCoordinator disposed.");
    }

    private void OnNotificationCaptured(object? sender, CapturedNotification notification)
    {
        EnqueueEligibleNotification(notification, sourceLabel: "captured", completion: null, CancellationToken.None);
    }

    private void OnNotificationUpdated(object? sender, CapturedNotification notification)
    {
        if (notification.Origin != NotificationCaptureOrigin.LiveEvent)
        {
            return;
        }

        EnqueueEligibleNotification(notification, sourceLabel: "updated", completion: null, CancellationToken.None);
    }

    /// <summary>
    /// Internal awaitable entry point for deterministic lifecycle and queue testing.
    /// </summary>
    internal Task ProcessCapturedInternalAsync(
        CapturedNotification notification,
        CancellationToken externalCancellationToken = default)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool enqueued = EnqueueEligibleNotification(
            notification,
            sourceLabel: "captured",
            completion: completion,
            externalCancellationToken);

        return enqueued ? completion.Task : Task.CompletedTask;
    }

    private bool EnqueueEligibleNotification(
        CapturedNotification notification,
        string sourceLabel,
        TaskCompletionSource? completion,
        CancellationToken externalCancellationToken)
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
                return false;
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
            LogPolicyRejection(notification, decision, sourceLabel);
            return false;
        }

        // If ntfy is disabled/unconfigured and only Relay forwarding is active, reserve key to prevent duplicate Relay sends.
        bool reservedForRelayOnly = false;
        if (!decision.ShouldForward && relayEligible)
        {
            string relayKey = ForwardingPolicy.ComputeReservationKey(notification);
            if (!_policy.TryReserveId(relayKey))
            {
                _logger.Info("Delivery", $"Skipped duplicate Relay notification {notification.NormalizedId} ({sourceLabel}).");
                return false;
            }

            reservedForRelayOnly = true;
        }

        var work = new QueuedNotificationWork(
            notification,
            settingsSnapshot,
            tokenSnapshot,
            decision,
            relayEligible,
            reservedForRelayOnly,
            sourceLabel,
            externalCancellationToken,
            completion);

        if (!_workChannel.Writer.TryWrite(work))
        {
            if (decision.ShouldForward || reservedForRelayOnly)
            {
                _policy.ReleaseOnFailure(notification);
            }

            lock (_syncLock)
            {
                if (_isDisposed)
                {
                    return false;
                }

                _failedCount++;
                _lastOutcomeError = true;
                _lastTerminalOutcome = DeliveryTerminalOutcome.Failed;
                _lastOutcomeMessage = $"Forwarding queue full ({_queueCapacity} pending); notification could not be queued.";
            }

            _logger.Warning(
                "Delivery",
                $"Forwarding queue full (capacity={_queueCapacity}); failed to enqueue notification {notification.NormalizedId} ({sourceLabel}).");
            EmitStatusChanged();
            return false;
        }

        int currentQueueDepth;
        lock (_syncLock)
        {
            _queuedCount++;
            currentQueueDepth = _queuedCount;
        }

        _logger.Info(
            "Delivery",
            $"Queued notification {notification.NormalizedId} ({sourceLabel}; queueDepth={currentQueueDepth}).");
        EmitStatusChanged();
        return true;
    }

    private void LogPolicyRejection(CapturedNotification notification, ForwardingDecision decision, string sourceLabel)
    {
        if (decision.Kind == ForwardingDecisionKind.RejectInitialRetrieval)
        {
            // Initial Action Center history is intentionally not forwarded and would spam logs on startup.
            return;
        }

        if (decision.Kind == ForwardingDecisionKind.RejectFiltered)
        {
            _logger.Info("Delivery", $"Filtered notification {notification.NormalizedId} ({sourceLabel}): {decision.Reason}");
        }
        else if (decision.Kind is ForwardingDecisionKind.RejectEmptyOrInvalid or ForwardingDecisionKind.RejectNotConfigured)
        {
            _logger.Warning("Delivery", $"Rejected notification {notification.NormalizedId} ({sourceLabel}): {decision.Kind} ({decision.Reason})");
        }
        else
        {
            _logger.Info("Delivery", $"Skipped notification {notification.NormalizedId} ({sourceLabel}): {decision.Kind}.");
        }
    }

    private async Task RunQueueDispatcherAsync()
    {
        CancellationToken shutdownToken = _disposeCts.Token;

        try
        {
            while (await _workChannel.Reader.WaitToReadAsync(shutdownToken).ConfigureAwait(false))
            {
                // Acquire a concurrency slot BEFORE dequeuing so pending items remain inside the bounded
                // channel, preserving exact queue capacity semantics and accurate QueuedCount reporting.
                await _concurrencyGate.WaitAsync(shutdownToken).ConfigureAwait(false);

                if (!_workChannel.Reader.TryRead(out QueuedNotificationWork? work))
                {
                    try
                    {
                        _concurrencyGate.Release();
                    }
                    catch (ObjectDisposedException)
                    {
                        // Ignore release races during shutdown.
                    }

                    continue;
                }

                lock (_syncLock)
                {
                    _queuedCount = Math.Max(0, _queuedCount - 1);
                }

                _ = ExecuteQueuedWorkAsync(work);
            }
        }
        catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested || _isDisposed)
        {
            // Clean shutdown.
        }
        catch (Exception ex)
        {
            _logger.Error("Delivery", "Unexpected error in forwarding queue dispatcher loop.", ex);
        }
    }

    private async Task ExecuteQueuedWorkAsync(QueuedNotificationWork work)
    {
        bool markedDelivering = false;
        bool markedRetrying = false;

        try
        {
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token, work.ExternalCancellationToken);
            CancellationToken effectiveToken = linkedCts.Token;

            lock (_syncLock)
            {
                if (_isDisposed)
                {
                    if (work.Decision.ShouldForward || work.ReservedForRelayOnly)
                    {
                        _policy.ReleaseOnFailure(work.Notification);
                    }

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
                        string targetLabel = work.Decision.ShouldForward ? "ntfy" : "Relay";
                        _lastOutcomeMessage = $"Temporary {targetLabel} issue — retrying delivery (attempt {nextAttempt}/{maxAttempts})...";
                        shouldEmit = true;
                    }
                }

                if (shouldEmit)
                {
                    EmitStatusChanged();
                }
            }

            NtfyDeliveryResult result = work.Decision.ShouldForward
                ? await _deliveryService.SendNotificationAsync(
                    work.Notification,
                    work.SettingsSnapshot,
                    work.TokenSnapshot,
                    effectiveToken,
                    HandleRetryScheduled).ConfigureAwait(false)
                : new NtfyDeliveryResult(false, null, "ntfy forwarding disabled.", false, NtfyFailureKind.None, 0);

            DeliveryTargetResult? relayResult = null;
            if (work.RelayEligible && _relayTarget is not null && !effectiveToken.IsCancellationRequested)
            {
                relayResult = await _relayTarget.DeliverAsync(work.Notification, effectiveToken, HandleRetryScheduled).ConfigureAwait(false);
            }

            bool anySuccess = (work.Decision.ShouldForward && result.Success) || (relayResult?.Success == true);
            bool anyCanceled = (work.Decision.ShouldForward && result.IsCanceled) || (relayResult?.IsCanceled == true);
            bool anyFailure = (work.Decision.ShouldForward && !result.Success && !result.IsCanceled)
                || (relayResult is { Success: false, IsCanceled: false });

            lock (_syncLock)
            {
                DecrementInFlightLocked(ref markedDelivering, ref markedRetrying);

                if (anySuccess && !anyFailure)
                {
                    _forwardedCount++;
                    _lastOutcomeError = false;
                    _lastTerminalOutcome = DeliveryTerminalOutcome.Succeeded;
                    int? statusCode = work.Decision.ShouldForward ? result.HttpStatusCode : relayResult?.HttpStatusCode;
                    _lastOutcomeMessage = $"Last live notification delivered (HTTP {statusCode}) at {DateTimeOffset.Now:HH:mm:ss}.";
                }
                else if (anyCanceled && !anyFailure)
                {
                    if (work.Decision.ShouldForward || work.ReservedForRelayOnly)
                    {
                        _policy.ReleaseOnFailure(work.Notification);
                    }

                    _lastTerminalOutcome = DeliveryTerminalOutcome.Canceled;
                    if (!_lastOutcomeError)
                    {
                        _lastOutcomeMessage = BuildIdleStatusMessage(_currentSettings, HasResolvedTokenLocked());
                    }
                }
                else
                {
                    if ((work.Decision.ShouldForward && !result.Success) || (work.ReservedForRelayOnly && relayResult?.Success != true))
                    {
                        _policy.ReleaseOnFailure(work.Notification);
                    }

                    _failedCount++;
                    _lastOutcomeError = true;
                    _lastTerminalOutcome = DeliveryTerminalOutcome.Failed;
                    _lastOutcomeMessage = (work.Decision.ShouldForward && !result.Success)
                        ? result.Message
                        : (relayResult?.Message ?? "Outbound delivery failed.");
                }
            }

            EmitStatusChanged();
        }
        catch (OperationCanceledException) when (work.ExternalCancellationToken.IsCancellationRequested || _isDisposed)
        {
            if (work.Decision.ShouldForward || work.ReservedForRelayOnly)
            {
                _policy.ReleaseOnFailure(work.Notification);
            }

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
            if (work.Decision.ShouldForward || work.ReservedForRelayOnly)
            {
                _policy.ReleaseOnFailure(work.Notification);
            }

            _logger.Error("Delivery", $"Unhandled error forwarding notification {work.Notification.NormalizedId}.", ex);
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

            try
            {
                _concurrencyGate.Release();
            }
            catch (ObjectDisposedException)
            {
                // Ignore release races during shutdown.
            }

            work.Completion?.TrySetResult();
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
            : (_activeDeliveringCount > 0 || _queuedCount > 0)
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
            ActiveRetryCount: _activeRetryingCount,
            QueuedCount: _queuedCount);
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

    private sealed record QueuedNotificationWork(
        CapturedNotification Notification,
        NtfySettings SettingsSnapshot,
        string? TokenSnapshot,
        ForwardingDecision Decision,
        bool RelayEligible,
        bool ReservedForRelayOnly,
        string SourceLabel,
        CancellationToken ExternalCancellationToken,
        TaskCompletionSource? Completion);
}
