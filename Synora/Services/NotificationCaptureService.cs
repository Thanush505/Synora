using System.Runtime.InteropServices;
using Synora.Logging;
using Synora.Models;
using Windows.Foundation.Metadata;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Synora.Services;

/// <summary>
/// Event and state contract for Windows notification capture, enabling decoupled coordination and testing.
/// </summary>
public interface INotificationCaptureEvents
{
    event EventHandler<CaptureStatusSnapshot>? StatusChanged;
    event EventHandler<CapturedNotification>? NotificationCaptured;
    CaptureEngineState CurrentState { get; }
}

/// <summary>
/// Optional event contract for live in-place updates to previously observed Windows notifications.
/// </summary>
public interface INotificationUpdateEvents
{
    event EventHandler<CapturedNotification>? NotificationUpdated;
}

/// <summary>
/// Retrieves accessible Windows toast notifications and monitors live notification changes via UserNotificationListener.
/// </summary>
public sealed class NotificationCaptureService : INotificationCaptureEvents, INotificationUpdateEvents, IDisposable
{
    private const string ListenerTypeName = "Windows.UI.Notifications.Management.UserNotificationListener";

    private readonly NotificationPermissionService _permissionService;
    private readonly NotificationProcessor _processor = new();
    private readonly AppLogger _logger;
    private readonly Lock _syncLock = new();
    private readonly HashSet<uint> _trackedIds = [];
    private readonly HashSet<string> _trackedFallbackKeys = [];

    private UserNotificationListener? _listener;
    private CancellationTokenSource? _sessionCts;
    private long _sessionId;
    private bool _isSubscribed;
    private bool _isDisposed;

    public NotificationCaptureService(NotificationPermissionService permissionService, AppLogger logger)
    {
        _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _logger.Info("Capture", "NotificationCaptureService initialized.");
    }

    public event EventHandler<CaptureStatusSnapshot>? StatusChanged;
    public event EventHandler<CapturedNotification>? NotificationCaptured;
    public event EventHandler<CapturedNotification>? NotificationUpdated;
    public event EventHandler<uint>? NotificationRemoved;

    public CaptureEngineState CurrentState { get; private set; } = CaptureEngineState.Stopped;
    public string CurrentStatusMessage { get; private set; } = "Capture engine is stopped.";
    public string? CurrentErrorMessage { get; private set; }

    /// <summary>
    /// Validates permission, subscribes to live notification changes, and performs initial notification retrieval.
    /// </summary>
    public async Task<bool> StartAsync()
    {
        long activeSessionId;
        CancellationToken sessionToken;

        lock (_syncLock)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);

            if (CurrentState is CaptureEngineState.Starting or CaptureEngineState.Running)
            {
                _logger.Info("Capture", $"StartAsync ignored because engine is already in state {CurrentState}.");
                return true;
            }

            _sessionId++;
            activeSessionId = _sessionId;
            _sessionCts?.Cancel();
            _sessionCts?.Dispose();
            _sessionCts = new CancellationTokenSource();
            sessionToken = _sessionCts.Token;

            SetStateLocked(CaptureEngineState.Starting, "Validating notification access and starting capture...", null);
        }

        _logger.Info("Capture", $"Starting capture session #{activeSessionId}. Validating permission state.");
        EmitStatusChanged();

        NotificationAccessSnapshot access = _permissionService.CheckAccessStatus();
        if (access.State != NotificationAccessState.AccessGranted)
        {
            CaptureEngineState targetState = access.State == NotificationAccessState.Error
                ? CaptureEngineState.Error
                : CaptureEngineState.PermissionRequired;

            string message = access.State switch
            {
                NotificationAccessState.AccessUnavailable => access.Headline,
                NotificationAccessState.AccessDenied => "Notification access is denied. Enable access in Windows Settings before starting capture.",
                NotificationAccessState.NotRequested => "Notification access has not been granted yet. Grant notification access first.",
                _ => access.Headline
            };

            lock (_syncLock)
            {
                if (activeSessionId != _sessionId || _isDisposed)
                {
                    return false;
                }

                SetStateLocked(targetState, message, access.ErrorMessage);
            }

            _logger.Warning("Capture", $"Capture start halted: PermissionState={access.State}, RawApiStatus={access.RawApiStatus}.");
            EmitStatusChanged();
            return false;
        }

        if (!ApiInformation.IsTypePresent(ListenerTypeName))
        {
            const string msg = "Windows UserNotificationListener API is unavailable on this environment.";
            lock (_syncLock)
            {
                SetStateLocked(CaptureEngineState.Error, msg, msg);
            }

            _logger.Error("Capture", msg);
            EmitStatusChanged();
            return false;
        }

        UserNotificationListener? listener;
        try
        {
            listener = UserNotificationListener.Current;
        }
        catch (Exception ex)
        {
            _logger.Error("Capture", "Failed to obtain UserNotificationListener.Current while starting capture.", ex);
            lock (_syncLock)
            {
                SetStateLocked(CaptureEngineState.Error, "Unable to access Windows notification listener.", ex.Message);
            }

            EmitStatusChanged();
            return false;
        }

        if (listener is null)
        {
            const string msg = "Windows did not return a UserNotificationListener instance.";
            lock (_syncLock)
            {
                SetStateLocked(CaptureEngineState.Error, msg, msg);
            }

            _logger.Error("Capture", msg);
            EmitStatusChanged();
            return false;
        }

        // Subscribe before initial retrieval so notifications arriving mid-snapshot are not missed.
        lock (_syncLock)
        {
            if (activeSessionId != _sessionId || sessionToken.IsCancellationRequested || _isDisposed)
            {
                return false;
            }

            _listener = listener;
            if (!_isSubscribed)
            {
                _listener.NotificationChanged += OnNotificationChanged;
                _isSubscribed = true;
                _logger.Info("Capture", $"Subscribed to UserNotificationListener.NotificationChanged (session #{activeSessionId}).");
            }
        }

        try
        {
            _logger.Info("Capture", $"Requesting initial toast notifications via GetNotificationsAsync (session #{activeSessionId}).");
            IReadOnlyList<UserNotification> notifications = await listener.GetNotificationsAsync(NotificationKinds.Toast);

            lock (_syncLock)
            {
                if (activeSessionId != _sessionId || sessionToken.IsCancellationRequested || _isDisposed)
                {
                    _logger.Info("Capture", $"Initial retrieval completed after session #{activeSessionId} was stopped; discarding results.");
                    return false;
                }
            }

            int totalCount = notifications?.Count ?? 0;
            int addedCount = 0;
            int updatedCount = 0;
            int excludedCount = 0;
            int skippedCount = 0;

            if (notifications is not null)
            {
                foreach (UserNotification item in notifications)
                {
                    if (sessionToken.IsCancellationRequested)
                    {
                        break;
                    }

                    NotificationProcessingResult result = ProcessIncomingNotification(item, NotificationCaptureOrigin.InitialRetrieval);
                    switch (result.Outcome)
                    {
                        case NotificationProcessingOutcome.Excluded:
                            excludedCount++;
                            continue;

                        case NotificationProcessingOutcome.Invalid:
                        case NotificationProcessingOutcome.Error:
                            skippedCount++;
                            continue;
                    }

                    CapturedNotification converted = result.Notification!;
                    bool isDuplicateOrUpdate = TrackNotification(converted, out bool isNew);
                    if (isNew)
                    {
                        addedCount++;
                        NotificationCaptured?.Invoke(this, converted);
                    }
                    else if (isDuplicateOrUpdate)
                    {
                        updatedCount++;
                        NotificationUpdated?.Invoke(this, converted);
                    }
                    else
                    {
                        skippedCount++;
                    }
                }
            }

            int capturedCount = addedCount + updatedCount;

            lock (_syncLock)
            {
                if (activeSessionId != _sessionId || sessionToken.IsCancellationRequested || _isDisposed)
                {
                    return false;
                }

                SetStateLocked(
                    CaptureEngineState.Running,
                    $"Capture active — retrieved {capturedCount} toast notification(s).",
                    null);
            }

            _logger.Info(
                "Capture",
                $"Initial retrieval finished (session #{activeSessionId}): Retrieved={totalCount}, Added={addedCount}, Updated={updatedCount}, Excluded={excludedCount}, Skipped={skippedCount}. Monitoring active.");
            EmitStatusChanged();
            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Error("Capture", "UnauthorizedAccessException during initial notification retrieval.", ex);
            RollbackFailedStart(activeSessionId, CaptureEngineState.PermissionRequired, "Windows denied access to read notifications.", ex.Message);
            return false;
        }
        catch (COMException ex)
        {
            _logger.Error("Capture", "COMException during initial notification retrieval.", ex);
            RollbackFailedStart(activeSessionId, CaptureEngineState.Error, "Windows reported a platform error while retrieving notifications.", $"{ex.Message} (0x{ex.HResult:X8})");
            return false;
        }
        catch (Exception ex)
        {
            _logger.Error("Capture", "Unexpected exception while starting notification capture.", ex);
            RollbackFailedStart(activeSessionId, CaptureEngineState.Error, "Failed to start notification capture.", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Stops live notification monitoring and unsubscribes from Windows listener events.
    /// </summary>
    public void Stop()
    {
        bool wasActiveOrSubscribed = false;

        lock (_syncLock)
        {
            _sessionId++;
            _sessionCts?.Cancel();
            _sessionCts?.Dispose();
            _sessionCts = null;

            if (_listener is not null && _isSubscribed)
            {
                _listener.NotificationChanged -= OnNotificationChanged;
                _isSubscribed = false;
                wasActiveOrSubscribed = true;
            }

            _listener = null;

            if (CurrentState != CaptureEngineState.Stopped)
            {
                SetStateLocked(CaptureEngineState.Stopped, "Capture engine is stopped.", null);
                wasActiveOrSubscribed = true;
            }
        }

        if (wasActiveOrSubscribed)
        {
            _logger.Info("Capture", "Capture stopped and NotificationChanged event unsubscribed.");
            EmitStatusChanged();
        }
    }

    /// <summary>
    /// Clears the in-memory deduplication tracking set when the UI notification list is cleared.
    /// </summary>
    public void ClearDeduplicationCache()
    {
        lock (_syncLock)
        {
            _trackedIds.Clear();
            _trackedFallbackKeys.Clear();
        }

        _logger.Info("Capture", "Cleared in-memory notification deduplication tracking cache.");
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_isDisposed)
            {
                return;
            }
        }

        Stop();

        lock (_syncLock)
        {
            _isDisposed = true;
            _trackedIds.Clear();
            _trackedFallbackKeys.Clear();
        }

        _logger.Info("Capture", "NotificationCaptureService disposed.");
    }

    private void OnNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
    {
        lock (_syncLock)
        {
            if (_isDisposed || !_isSubscribed || CurrentState is not (CaptureEngineState.Starting or CaptureEngineState.Running))
            {
                return;
            }
        }

        try
        {
            switch (args.ChangeKind)
            {
                case UserNotificationChangedKind.Added:
                {
                    _logger.Info("Capture", $"NotificationChanged received: ChangeKind=Added, NotificationId={args.UserNotificationId}.");
                    UserNotification? notification = null;

                    try
                    {
                        notification = sender.GetNotification(args.UserNotificationId);
                    }
                    catch (Exception ex)
                    {
                        _logger.Error("Capture", $"Failed to fetch UserNotification for Id={args.UserNotificationId}.", ex);
                        return;
                    }

                    if (notification is null)
                    {
                        _logger.Info("Capture", $"GetNotification returned null on initial attempt for NotificationId={args.UserNotificationId}; scheduling single 50ms retry.");
                        _ = RetryFetchNullNotificationAsync(sender, args.UserNotificationId);
                        return;
                    }

                    DispatchLiveNotification(notification);

                    break;
                }

                case UserNotificationChangedKind.Removed:
                {
                    _logger.Info("Capture", $"NotificationChanged received: ChangeKind=Removed, NotificationId={args.UserNotificationId}.");
                    bool removedFromTracking;
                    lock (_syncLock)
                    {
                        removedFromTracking = _trackedIds.Remove(args.UserNotificationId);
                    }

                    if (removedFromTracking)
                    {
                        NotificationRemoved?.Invoke(this, args.UserNotificationId);
                    }

                    break;
                }

                default:
                    _logger.Warning("Capture", $"Unexpected NotificationChanged kind '{args.ChangeKind}' for NotificationId={args.UserNotificationId}.");
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Capture", $"Unhandled error processing NotificationChanged for Id={args.UserNotificationId}.", ex);
        }
    }

    private void DispatchLiveNotification(UserNotification notification)
    {
        NotificationProcessingResult result = ProcessIncomingNotification(notification, NotificationCaptureOrigin.LiveEvent);
        if (result.Outcome != NotificationProcessingOutcome.Accepted || result.Notification is null)
        {
            return;
        }

        CapturedNotification captured = result.Notification;
        bool updatedExisting = TrackNotification(captured, out bool isNew);
        if (isNew)
        {
            NotificationCaptured?.Invoke(this, captured);
        }
        else if (updatedExisting)
        {
            NotificationUpdated?.Invoke(this, captured);
        }
    }

    private async Task RetryFetchNullNotificationAsync(UserNotificationListener sender, uint notificationId)
    {
        try
        {
            await Task.Delay(50).ConfigureAwait(false);

            lock (_syncLock)
            {
                if (_isDisposed || !_isSubscribed || CurrentState is not (CaptureEngineState.Starting or CaptureEngineState.Running))
                {
                    return;
                }
            }

            UserNotification? retryNotification = sender.GetNotification(notificationId);
            if (retryNotification is null)
            {
                _logger.Warning("Capture", $"GetNotification returned null for NotificationId={notificationId} after retry (likely dismissed immediately).");
                return;
            }

            _logger.Info("Capture", $"Recovered NotificationId={notificationId} on 50ms retry.");
            DispatchLiveNotification(retryNotification);
        }
        catch (Exception ex)
        {
            _logger.Warning("Capture", $"Retry fetch failed for NotificationId={notificationId}: {ex.GetType().Name}.");
        }
    }

    private void RollbackFailedStart(long sessionId, CaptureEngineState state, string statusMessage, string errorMessage)
    {
        lock (_syncLock)
        {
            if (sessionId != _sessionId || _isDisposed)
            {
                return;
            }

            if (_listener is not null && _isSubscribed)
            {
                _listener.NotificationChanged -= OnNotificationChanged;
                _isSubscribed = false;
            }

            _listener = null;
            _sessionCts?.Cancel();
            _sessionCts?.Dispose();
            _sessionCts = null;

            SetStateLocked(state, statusMessage, errorMessage);
        }

        EmitStatusChanged();
    }

    private bool TrackNotification(CapturedNotification notification, out bool isNew)
    {
        lock (_syncLock)
        {
            if (notification.NotificationId != 0)
            {
                if (_trackedIds.Add(notification.NotificationId))
                {
                    isNew = true;
                    return true;
                }

                // Known ID re-observed (e.g., live event + initial snapshot overlap or in-place notification update).
                isNew = false;
                return true;
            }

            if (_trackedFallbackKeys.Add(notification.DeduplicationKey))
            {
                isNew = true;
                return true;
            }

            isNew = false;
            return false;
        }
    }

    private NotificationProcessingResult ProcessIncomingNotification(UserNotification? userNotification, NotificationCaptureOrigin origin)
    {
        if (userNotification is null)
        {
            return new NotificationProcessingResult(NotificationProcessingOutcome.Invalid, null, "UserNotification was null.");
        }

        uint id = 0;
        try
        {
            id = userNotification.Id;
        }
        catch (Exception ex)
        {
            _logger.Warning("Capture", $"Failed reading UserNotification.Id: {ex.GetType().Name}.");
        }

        RawNotificationData raw = ExtractRawData(userNotification, id, origin);
        NotificationProcessingResult result = _processor.Process(raw);

        switch (result.Outcome)
        {
            case NotificationProcessingOutcome.Excluded when origin == NotificationCaptureOrigin.LiveEvent:
                _logger.Info("Capture", $"NotificationChanged ignored (excluded source): NotificationId={id}.");
                break;

            case NotificationProcessingOutcome.Invalid:
                _logger.Warning("Capture", $"Discarded invalid notification (Origin={origin}, NotificationId={id}): {result.Reason}");
                break;

            case NotificationProcessingOutcome.Error:
                _logger.Error("Capture", $"Notification normalization failed (Origin={origin}, NotificationId={id}): {result.Reason}");
                break;
        }

        return result;
    }

    private RawNotificationData ExtractRawData(UserNotification userNotification, uint id, NotificationCaptureOrigin origin)
    {
        DateTimeOffset? creationTime = null;
        try
        {
            creationTime = userNotification.CreationTime;
        }
        catch (Exception ex)
        {
            _logger.Warning("Capture", $"Could not read CreationTime for NotificationId={id}: {ex.GetType().Name}.");
        }

        string? aumid = null;
        string? appDisplayName = null;
        try
        {
            aumid = userNotification.AppInfo?.AppUserModelId;
            appDisplayName = userNotification.AppInfo?.DisplayInfo?.DisplayName;
        }
        catch (Exception ex)
        {
            _logger.Warning("Capture", $"Could not read AppInfo metadata for NotificationId={id}: {ex.GetType().Name}.");
        }

        List<string?>? textElements = null;
        try
        {
            NotificationVisual? visual = userNotification.Notification?.Visual;
            NotificationBinding? toastBinding = visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            if (toastBinding is null && visual?.Bindings is { Count: > 0 } bindings)
            {
                toastBinding = bindings[0];
            }

            if (toastBinding is not null)
            {
                IReadOnlyList<AdaptiveNotificationText> elements = toastBinding.GetTextElements();
                if (elements is not null && elements.Count > 0)
                {
                    textElements = new List<string?>(elements.Count);
                    foreach (AdaptiveNotificationText element in elements)
                    {
                        textElements.Add(element?.Text);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warning("Capture", $"Could not extract notification text elements for NotificationId={id}: {ex.GetType().Name}.");
        }

        return new RawNotificationData(
            NotificationId: id,
            AppUserModelId: aumid,
            AppDisplayName: appDisplayName,
            TextElements: textElements,
            RawCreationTime: creationTime,
            CapturedAtUtc: DateTimeOffset.UtcNow,
            Origin: origin);
    }

    private void SetStateLocked(CaptureEngineState state, string statusMessage, string? errorMessage)
    {
        CurrentState = state;
        CurrentStatusMessage = statusMessage;
        CurrentErrorMessage = errorMessage;
    }

    private void EmitStatusChanged()
    {
        CaptureStatusSnapshot snapshot;
        lock (_syncLock)
        {
            snapshot = new CaptureStatusSnapshot(CurrentState, CurrentStatusMessage, CurrentErrorMessage);
        }

        StatusChanged?.Invoke(this, snapshot);
    }
}
