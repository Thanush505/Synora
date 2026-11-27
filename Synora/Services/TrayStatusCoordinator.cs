using Synora.Configuration;
using Synora.Logging;
using Synora.Models;

namespace Synora.Services;

/// <summary>
/// Sink receiving centralized, privacy-safe system tray status updates.
/// </summary>
public interface ITrayStatusSink
{
    void UpdateStatus(TrayOperationalStatus status);
}

/// <summary>
/// Immutable, privacy-safe representation of Synora's operational state for the Windows system tray.
/// Constructed strictly from bounded enums and counts — never contains notification content, topics, URLs, or secrets.
/// </summary>
public sealed record TrayOperationalStatus(
    CaptureEngineState CaptureState,
    bool IsForwardingEnabled,
    bool IsNtfyConfigured,
    DeliveryActivityState DeliveryActivity,
    DeliveryTerminalOutcome LastTerminalOutcome,
    int ActiveDeliveryCount,
    int ActiveRetryCount,
    string TooltipText,
    string CaptureMenuText,
    string ForwardingMenuText)
{
    public const int MaxWin32TooltipLength = 127;

    public static TrayOperationalStatus Create(
        CaptureEngineState captureState,
        DeliveryStatusSnapshot delivery)
    {
        ArgumentNullException.ThrowIfNull(delivery);

        string captureShort = captureState switch
        {
            CaptureEngineState.Running => "Capture: Active",
            CaptureEngineState.Starting => "Capture: Starting",
            CaptureEngineState.PermissionRequired => "Capture: Needs Permission",
            CaptureEngineState.Error => "Capture: Unavailable",
            _ => "Capture: Stopped"
        };

        string forwardingShort = ResolveForwardingOrDeliveryLabel(delivery);
        string rawTooltip = $"{AppMetadata.AppName} | {captureShort} | {forwardingShort}";
        string clampedTooltip = rawTooltip.Length <= MaxWin32TooltipLength
            ? rawTooltip
            : rawTooltip[..MaxWin32TooltipLength];

        return new TrayOperationalStatus(
            CaptureState: captureState,
            IsForwardingEnabled: delivery.IsForwardingEnabled,
            IsNtfyConfigured: delivery.IsConfigured,
            DeliveryActivity: delivery.ActivityState,
            LastTerminalOutcome: delivery.LastTerminalOutcome,
            ActiveDeliveryCount: delivery.ActiveDeliveryCount,
            ActiveRetryCount: delivery.ActiveRetryCount,
            TooltipText: clampedTooltip,
            CaptureMenuText: captureShort,
            ForwardingMenuText: forwardingShort);
    }

    private static string ResolveForwardingOrDeliveryLabel(DeliveryStatusSnapshot delivery)
    {
        if (!delivery.IsForwardingEnabled)
        {
            return "Forwarding: Disabled";
        }

        if (!delivery.IsConfigured)
        {
            return "Forwarding: Needs Config";
        }

        if (delivery.ActivityState == DeliveryActivityState.Retrying || delivery.ActiveRetryCount > 0)
        {
            return "Delivery: Retrying";
        }

        if (delivery.ActivityState == DeliveryActivityState.Delivering || delivery.ActiveDeliveryCount > 0)
        {
            return "Delivery: Delivering";
        }

        if (delivery.LastTerminalOutcome == DeliveryTerminalOutcome.Failed || delivery.HasError)
        {
            return "Delivery: Failed";
        }

        return "Forwarding: Enabled";
    }
}

/// <summary>
/// Centralizes event-driven operational status from notification capture and outbound ntfy delivery,
/// publishing deduplicated, thread-safe status snapshots to the system tray.
/// </summary>
public sealed class TrayStatusCoordinator : IDisposable
{
    private readonly INotificationCaptureEvents _captureSource;
    private readonly IDeliveryStatusSource _deliverySource;
    private readonly ITrayStatusSink _traySink;
    private readonly AppLogger _logger;
    private readonly Lock _syncLock = new();

    private CaptureEngineState _captureState;
    private DeliveryStatusSnapshot _deliverySnapshot;
    private TrayOperationalStatus _currentStatus;
    private bool _isDisposed;

    public TrayStatusCoordinator(
        INotificationCaptureEvents captureSource,
        IDeliveryStatusSource deliverySource,
        ITrayStatusSink traySink,
        AppLogger logger)
    {
        _captureSource = captureSource ?? throw new ArgumentNullException(nameof(captureSource));
        _deliverySource = deliverySource ?? throw new ArgumentNullException(nameof(deliverySource));
        _traySink = traySink ?? throw new ArgumentNullException(nameof(traySink));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _captureState = _captureSource.CurrentState;
        _deliverySnapshot = _deliverySource.GetStatusSnapshot();
        _currentStatus = TrayOperationalStatus.Create(_captureState, _deliverySnapshot);

        _captureSource.StatusChanged += OnCaptureStatusChanged;
        _deliverySource.DeliveryStatusChanged += OnDeliveryStatusChanged;

        _traySink.UpdateStatus(_currentStatus);
    }

    public event EventHandler<TrayOperationalStatus>? StatusChanged;

    public TrayOperationalStatus CurrentStatus
    {
        get
        {
            lock (_syncLock)
            {
                return _currentStatus;
            }
        }
    }

    public void Refresh()
    {
        TrayOperationalStatus? updated = null;
        lock (_syncLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _captureState = _captureSource.CurrentState;
            _deliverySnapshot = _deliverySource.GetStatusSnapshot();
            updated = RecomputeLocked();
        }

        if (updated is not null)
        {
            Publish(updated);
        }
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
        }

        _captureSource.StatusChanged -= OnCaptureStatusChanged;
        _deliverySource.DeliveryStatusChanged -= OnDeliveryStatusChanged;
    }

    private void OnCaptureStatusChanged(object? sender, CaptureStatusSnapshot snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        TrayOperationalStatus? updated;
        lock (_syncLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _captureState = snapshot.State;
            updated = RecomputeLocked();
        }

        if (updated is not null)
        {
            Publish(updated);
        }
    }

    private void OnDeliveryStatusChanged(object? sender, DeliveryStatusSnapshot snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        TrayOperationalStatus? updated;
        lock (_syncLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _deliverySnapshot = snapshot;
            updated = RecomputeLocked();
        }

        if (updated is not null)
        {
            Publish(updated);
        }
    }

    private TrayOperationalStatus? RecomputeLocked()
    {
        TrayOperationalStatus next = TrayOperationalStatus.Create(_captureState, _deliverySnapshot);
        if (Equals(_currentStatus, next))
        {
            return null;
        }

        _currentStatus = next;
        return next;
    }

    private void Publish(TrayOperationalStatus status)
    {
        try
        {
            _traySink.UpdateStatus(status);
            StatusChanged?.Invoke(this, status);
        }
        catch (Exception ex)
        {
            _logger.Warning("Tray", $"Non-fatal error while updating tray status: {ex.Message}");
        }
    }
}
