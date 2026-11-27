using Synora.Models;
using Synora.Services;
using Synora.Tests.TestUtilities;

namespace Synora.Tests.Tray;

public sealed class TrayStatusAndDiagnosticsTests
{
    private static DeliveryStatusSnapshot CreateDeliverySnapshot(
        bool enabled = true,
        bool configured = true,
        bool hasError = false,
        DeliveryActivityState activity = DeliveryActivityState.Idle,
        DeliveryTerminalOutcome outcome = DeliveryTerminalOutcome.None,
        int activeDeliveries = 0,
        int activeRetries = 0,
        string statusMessage = "Idle") =>
        new(
            IsForwardingEnabled: enabled,
            IsConfigured: configured,
            ForwardedCount: 0,
            FailedCount: hasError ? 1 : 0,
            StatusBadgeText: "Active",
            StatusMessage: statusMessage,
            HasError: hasError,
            ActivityState: activity,
            LastTerminalOutcome: outcome,
            ActiveDeliveryCount: activeDeliveries,
            ActiveRetryCount: activeRetries);

    [Theory]
    [InlineData(CaptureEngineState.Stopped, "Synora | Capture: Stopped | Forwarding: Enabled")]
    [InlineData(CaptureEngineState.Starting, "Synora | Capture: Starting | Forwarding: Enabled")]
    [InlineData(CaptureEngineState.Running, "Synora | Capture: Active | Forwarding: Enabled")]
    [InlineData(CaptureEngineState.PermissionRequired, "Synora | Capture: Needs Permission | Forwarding: Enabled")]
    [InlineData(CaptureEngineState.Error, "Synora | Capture: Unavailable | Forwarding: Enabled")]
    public void CaptureStates_FormatExpectedTrayTooltips(CaptureEngineState captureState, string expectedTooltip)
    {
        TrayOperationalStatus status = TrayOperationalStatus.Create(captureState, CreateDeliverySnapshot());

        Assert.Equal(expectedTooltip, status.TooltipText);
        Assert.True(status.TooltipText.Length <= TrayOperationalStatus.MaxWin32TooltipLength);
    }

    [Fact]
    public void ForwardingAndConfigurationStates_ReflectedAccurately()
    {
        TrayOperationalStatus disabled = TrayOperationalStatus.Create(
            CaptureEngineState.Running,
            CreateDeliverySnapshot(enabled: false, configured: false));
        Assert.Equal("Synora | Capture: Active | Forwarding: Disabled", disabled.TooltipText);

        TrayOperationalStatus needsConfig = TrayOperationalStatus.Create(
            CaptureEngineState.Running,
            CreateDeliverySnapshot(enabled: true, configured: false));
        Assert.Equal("Synora | Capture: Active | Forwarding: Needs Config", needsConfig.TooltipText);

        TrayOperationalStatus enabled = TrayOperationalStatus.Create(
            CaptureEngineState.Running,
            CreateDeliverySnapshot(enabled: true, configured: true));
        Assert.Equal("Synora | Capture: Active | Forwarding: Enabled", enabled.TooltipText);
    }

    [Fact]
    public void DeliveryStates_Delivering_Retrying_Success_Exhaustion_AndCancellation_TransitionCleanly()
    {
        using var ws = new TestTempWorkspace();
        var capture = new ControllableCaptureSource(CaptureEngineState.Running);
        var delivery = new ControllableDeliverySource(CreateDeliverySnapshot());
        var sink = new RecordingTraySink();

        using var coordinator = new TrayStatusCoordinator(capture, delivery, sink, ws.Logger);
        Assert.Equal("Synora | Capture: Active | Forwarding: Enabled", sink.Latest!.TooltipText);

        // Delivering begins
        delivery.Publish(CreateDeliverySnapshot(activity: DeliveryActivityState.Delivering, activeDeliveries: 1));
        Assert.Equal("Synora | Capture: Active | Delivery: Delivering", sink.Latest!.TooltipText);

        // Retry begins
        delivery.Publish(CreateDeliverySnapshot(activity: DeliveryActivityState.Retrying, activeDeliveries: 1, activeRetries: 1));
        Assert.Equal("Synora | Capture: Active | Delivery: Retrying", sink.Latest!.TooltipText);

        // Delivery succeeds -> returns to baseline Enabled
        delivery.Publish(CreateDeliverySnapshot(activity: DeliveryActivityState.Idle, outcome: DeliveryTerminalOutcome.Succeeded));
        Assert.Equal("Synora | Capture: Active | Forwarding: Enabled", sink.Latest!.TooltipText);

        // Retry exhaustion -> shows Delivery: Failed
        delivery.Publish(CreateDeliverySnapshot(hasError: true, activity: DeliveryActivityState.Idle, outcome: DeliveryTerminalOutcome.Failed));
        Assert.Equal("Synora | Capture: Active | Delivery: Failed", sink.Latest!.TooltipText);

        // Cancellation from clean state -> returns to baseline Enabled
        delivery.Publish(CreateDeliverySnapshot(hasError: false, activity: DeliveryActivityState.Idle, outcome: DeliveryTerminalOutcome.Canceled));
        Assert.Equal("Synora | Capture: Active | Forwarding: Enabled", sink.Latest!.TooltipText);
    }

    [Fact]
    public void ConcurrentDeliveries_MaintainAccurateAggregateStateUntilAllFinish()
    {
        using var ws = new TestTempWorkspace();
        var capture = new ControllableCaptureSource(CaptureEngineState.Running);
        var delivery = new ControllableDeliverySource(CreateDeliverySnapshot());
        var sink = new RecordingTraySink();

        using var coordinator = new TrayStatusCoordinator(capture, delivery, sink, ws.Logger);

        // 2 notifications delivering, 1 enters retry -> aggregate shows Retrying
        delivery.Publish(CreateDeliverySnapshot(
            activity: DeliveryActivityState.Retrying,
            activeDeliveries: 2,
            activeRetries: 1));
        Assert.Equal("Synora | Capture: Active | Delivery: Retrying", sink.Latest!.TooltipText);

        // Retrying notification succeeds, 1 notification still delivering -> aggregate shows Delivering (not prematurely Idle!)
        delivery.Publish(CreateDeliverySnapshot(
            activity: DeliveryActivityState.Delivering,
            outcome: DeliveryTerminalOutcome.Succeeded,
            activeDeliveries: 1,
            activeRetries: 0));
        Assert.Equal("Synora | Capture: Active | Delivery: Delivering", sink.Latest!.TooltipText);

        // Second notification finishes -> returns cleanly to baseline Enabled
        delivery.Publish(CreateDeliverySnapshot(
            activity: DeliveryActivityState.Idle,
            outcome: DeliveryTerminalOutcome.Succeeded,
            activeDeliveries: 0,
            activeRetries: 0));
        Assert.Equal("Synora | Capture: Active | Forwarding: Enabled", sink.Latest!.TooltipText);
    }

    [Fact]
    public void TrayTooltipAndMenuText_RespectMaxLength_DeduplicateUpdates_AndNeverContainSecretsOrContent()
    {
        using var ws = new TestTempWorkspace();
        var capture = new ControllableCaptureSource(CaptureEngineState.Running);

        // Even if DeliveryStatusSnapshot.StatusMessage hypothetically contained arbitrary strings,
        // TrayOperationalStatus constructs tooltips strictly from bounded enums.
        const string sensitiveNoise = "SecretTitle SecretBody tk_secret_bearer_token my-private-topic";
        var initial = CreateDeliverySnapshot(statusMessage: sensitiveNoise);
        var delivery = new ControllableDeliverySource(initial);
        var sink = new RecordingTraySink();

        using var coordinator = new TrayStatusCoordinator(capture, delivery, sink, ws.Logger);

        Assert.Equal(1, sink.UpdateCount);
        Assert.True(sink.Latest!.TooltipText.Length <= TrayOperationalStatus.MaxWin32TooltipLength);
        Assert.DoesNotContain("SecretTitle", sink.Latest.TooltipText);
        Assert.DoesNotContain("SecretBody", sink.Latest.TooltipText);
        Assert.DoesNotContain("tk_secret_bearer_token", sink.Latest.TooltipText);
        Assert.DoesNotContain("my-private-topic", sink.Latest.TooltipText);
        Assert.DoesNotContain("tk_secret_bearer_token", sink.Latest.ForwardingMenuText);

        // Steady-state notification deliveries that keep identical operational status do not spam tray updates.
        delivery.Publish(initial);
        Assert.Equal(1, sink.UpdateCount);
    }

    [Fact]
    public void DisposedCoordinatorAndSystemTrayService_IgnoreSubsequentUpdatesSafely()
    {
        using var ws = new TestTempWorkspace();
        var capture = new ControllableCaptureSource(CaptureEngineState.Stopped);
        var delivery = new ControllableDeliverySource(CreateDeliverySnapshot(enabled: false));
        var sink = new RecordingTraySink();

        var coordinator = new TrayStatusCoordinator(capture, delivery, sink, ws.Logger);
        int countBeforeDispose = sink.UpdateCount;

        coordinator.Dispose();

        capture.Publish(CaptureEngineState.Running);
        delivery.Publish(CreateDeliverySnapshot(enabled: true, activity: DeliveryActivityState.Retrying, activeRetries: 1));

        Assert.Equal(countBeforeDispose, sink.UpdateCount);

        // SystemTrayService also ignores UpdateStatus calls after Dispose().
        var trayService = new SystemTrayService(ws.Logger);
        string initialTooltip = trayService.CurrentTooltip;
        trayService.Dispose();
        trayService.UpdateStatus(TrayOperationalStatus.Create(CaptureEngineState.Running, CreateDeliverySnapshot()));
        Assert.Equal(initialTooltip, trayService.CurrentTooltip);
    }

    private sealed class ControllableCaptureSource(CaptureEngineState initial) : INotificationCaptureEvents
    {
        public CaptureEngineState CurrentState { get; private set; } = initial;
        public event EventHandler<CaptureStatusSnapshot>? StatusChanged;
        public event EventHandler<CapturedNotification>? NotificationCaptured { add { } remove { } }

        public void Publish(CaptureEngineState next)
        {
            CurrentState = next;
            StatusChanged?.Invoke(this, new CaptureStatusSnapshot(next, next.ToString(), null));
        }
    }

    private sealed class ControllableDeliverySource(DeliveryStatusSnapshot initial) : IDeliveryStatusSource
    {
        private DeliveryStatusSnapshot _current = initial;
        public event EventHandler<DeliveryStatusSnapshot>? DeliveryStatusChanged;
        public DeliveryStatusSnapshot GetStatusSnapshot() => _current;

        public void Publish(DeliveryStatusSnapshot next)
        {
            _current = next;
            DeliveryStatusChanged?.Invoke(this, next);
        }
    }

    private sealed class RecordingTraySink : ITrayStatusSink
    {
        public int UpdateCount { get; private set; }
        public TrayOperationalStatus? Latest { get; private set; }

        public void UpdateStatus(TrayOperationalStatus status)
        {
            UpdateCount++;
            Latest = status;
        }
    }
}
