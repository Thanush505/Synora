using System.Net;
using Synora.Configuration;
using Synora.Models;
using Synora.Services;
using Synora.Tests.TestUtilities;

namespace Synora.Tests.Forwarding;

public sealed class CoordinatorRetryLifecycleTests
{
    private static NtfySettings ActiveSettings(
        NtfyAuthMode auth = NtfyAuthMode.None,
        bool hasToken = false) =>
        new(true, "https://ntfy.example.test", "coord-topic", auth, hasToken);

    [Fact]
    public async Task SuccessfulDeliveryAfterRetry_FinalizesReservationAndReturnsActivityToBaseline()
    {
        using var ws = new TestTempWorkspace();
        var capture = new FakeCaptureSource();
        var forwardingPolicy = new ForwardingPolicy();
        var retryPolicy = new NtfyRetryPolicy(maxAttempts: 3, delayAsync: (_, _) => Task.CompletedTask);

        int attempts = 0;
        var handler = new AsyncHttpHandler(req =>
        {
            attempts++;
            return Task.FromResult(attempts == 1
                ? new HttpResponseMessage(HttpStatusCode.BadGateway)
                : new HttpResponseMessage(HttpStatusCode.OK));
        });

        var seenActivities = new List<DeliveryActivityState>();
        using var deliveryService = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: retryPolicy);
        using var coordinator = new NotificationForwardingCoordinator(
            capture,
            forwardingPolicy,
            deliveryService,
            ActiveSettings(),
            ws.Logger);

        coordinator.DeliveryStatusChanged += (_, snap) => seenActivities.Add(snap.ActivityState);

        var notif = TestNotificationFactory.Create(101);
        await coordinator.ProcessCapturedInternalAsync(notif);

        Assert.Equal(2, attempts);
        Assert.Contains(DeliveryActivityState.Delivering, seenActivities);
        Assert.Contains(DeliveryActivityState.Retrying, seenActivities);

        DeliveryStatusSnapshot final = coordinator.GetStatusSnapshot();
        Assert.Equal(DeliveryActivityState.Idle, final.ActivityState);
        Assert.Equal(DeliveryTerminalOutcome.Succeeded, final.LastTerminalOutcome);
        Assert.Equal(1, final.ForwardedCount);
        Assert.Equal(0, final.FailedCount);

        // Reservation remains finalized: duplicate delivery of same notification is rejected.
        await coordinator.ProcessCapturedInternalAsync(notif);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task RetryExhaustion_ReleasesReservationSoNotificationIsNotStuck_AndRecoversActivityToIdle()
    {
        using var ws = new TestTempWorkspace();
        var capture = new FakeCaptureSource();
        var forwardingPolicy = new ForwardingPolicy();
        var retryPolicy = new NtfyRetryPolicy(maxAttempts: 3, delayAsync: (_, _) => Task.CompletedTask);

        bool serverHealthy = false;
        int attempts = 0;
        var handler = new AsyncHttpHandler(_ =>
        {
            attempts++;
            return Task.FromResult(serverHealthy
                ? new HttpResponseMessage(HttpStatusCode.OK)
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });

        using var deliveryService = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: retryPolicy);
        using var coordinator = new NotificationForwardingCoordinator(
            capture,
            forwardingPolicy,
            deliveryService,
            ActiveSettings(),
            ws.Logger);

        var notif = TestNotificationFactory.Create(102);
        await coordinator.ProcessCapturedInternalAsync(notif);

        DeliveryStatusSnapshot afterFailure = coordinator.GetStatusSnapshot();
        Assert.Equal(3, attempts);
        Assert.Equal(DeliveryActivityState.Idle, afterFailure.ActivityState);
        Assert.Equal(DeliveryTerminalOutcome.Failed, afterFailure.LastTerminalOutcome);
        Assert.Equal(1, afterFailure.FailedCount);
        Assert.True(afterFailure.HasError);

        // Because reservation was released on failure, a later re-delivery when server recovers succeeds.
        serverHealthy = true;
        await coordinator.ProcessCapturedInternalAsync(notif);

        DeliveryStatusSnapshot afterRecovery = coordinator.GetStatusSnapshot();
        Assert.Equal(4, attempts);
        Assert.Equal(1, afterRecovery.ForwardedCount);
        Assert.False(afterRecovery.HasError);
        Assert.Equal(DeliveryTerminalOutcome.Succeeded, afterRecovery.LastTerminalOutcome);
    }

    [Fact]
    public async Task DuplicateCapturesDuringRetry_CannotSpawnMultipleRetryChains()
    {
        using var ws = new TestTempWorkspace();
        var capture = new FakeCaptureSource();
        var forwardingPolicy = new ForwardingPolicy();

        var delayBarrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var enteredDelay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var retryPolicy = new NtfyRetryPolicy(
            maxAttempts: 3,
            delayAsync: async (_, token) =>
            {
                enteredDelay.TrySetResult();
                await delayBarrier.Task.WaitAsync(token);
            });

        int httpCalls = 0;
        var handler = new AsyncHttpHandler(_ =>
        {
            int current = Interlocked.Increment(ref httpCalls);
            return Task.FromResult(current == 1
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var deliveryService = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: retryPolicy);
        using var coordinator = new NotificationForwardingCoordinator(
            capture,
            forwardingPolicy,
            deliveryService,
            ActiveSettings(),
            ws.Logger);

        var notif = TestNotificationFactory.Create(103);
        Task firstChain = coordinator.ProcessCapturedInternalAsync(notif);
        await enteredDelay.Task;

        // While first retry chain is sleeping, fire two duplicate captures of the same notification.
        await coordinator.ProcessCapturedInternalAsync(notif);
        await coordinator.ProcessCapturedInternalAsync(notif);

        delayBarrier.TrySetResult();
        await firstChain;

        Assert.Equal(2, httpCalls);
        Assert.Equal(1, coordinator.GetStatusSnapshot().ForwardedCount);
    }

    [Fact]
    public async Task Filtering_InitialRetrieval_PhoneLink_MissingConfig_AndMissingCredentials_PreventAnyHttpAttempt()
    {
        using var ws = new TestTempWorkspace();
        var capture = new FakeCaptureSource();
        var forwardingPolicy = new ForwardingPolicy();
        var filterStore = new NotificationFilterSettingsStore(ws.Logger, ws.GetFilePath("filter.json"));
        var filtering = new NotificationFilteringService(filterStore, ws.Logger);
        filtering.SetMode(NotificationFilteringMode.Allowlist, out _);

        int httpCalls = 0;
        var handler = new AsyncHttpHandler(_ =>
        {
            Interlocked.Increment(ref httpCalls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var deliveryService = new NtfyDeliveryService(ws.Logger, handler);
        using var coordinator = new NotificationForwardingCoordinator(
            capture,
            forwardingPolicy,
            deliveryService,
            ActiveSettings(),
            ws.Logger,
            filteringService: filtering);

        // 1. Filtered (not in allowlist)
        await coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(201, "Blocked.App!App", "Blocked"));
        // 2. Initial retrieval
        await coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(202, origin: NotificationCaptureOrigin.InitialRetrieval));
        // 3. Phone Link
        await coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(203, "Microsoft.YourPhone_8wekyb3d8bbwe!App", "Phone Link"));

        // 4. Missing config (empty topic)
        coordinator.UpdateSettings(new NtfySettings(true, "https://ntfy.example.test", string.Empty));
        await coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(204));

        // 5. Missing Bearer credential
        coordinator.UpdateSettings(ActiveSettings(NtfyAuthMode.BearerToken, hasToken: false), bearerToken: null);
        await coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(205));

        Assert.Equal(0, httpCalls);
    }

    [Fact]
    public async Task CancellationDuringDelivery_ReleasesReservationDoesNotCountAsFailureAndReturnsToBaseline()
    {
        using var ws = new TestTempWorkspace();
        var capture = new FakeCaptureSource();
        var forwardingPolicy = new ForwardingPolicy();
        using var externalCts = new CancellationTokenSource();

        var retryPolicy = new NtfyRetryPolicy(
            maxAttempts: 3,
            delayAsync: (_, token) =>
            {
                externalCts.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            });

        int attempts = 0;
        var handler = new AsyncHttpHandler(_ =>
        {
            attempts++;
            return Task.FromResult(attempts == 1
                ? new HttpResponseMessage(HttpStatusCode.GatewayTimeout)
                : new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var deliveryService = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: retryPolicy);
        using var coordinator = new NotificationForwardingCoordinator(
            capture,
            forwardingPolicy,
            deliveryService,
            ActiveSettings(),
            ws.Logger);

        var notif = TestNotificationFactory.Create(301);
        await coordinator.ProcessCapturedInternalAsync(notif, externalCts.Token);

        DeliveryStatusSnapshot afterCancel = coordinator.GetStatusSnapshot();
        Assert.Equal(DeliveryActivityState.Idle, afterCancel.ActivityState);
        Assert.Equal(DeliveryTerminalOutcome.Canceled, afterCancel.LastTerminalOutcome);
        Assert.Equal(0, afterCancel.FailedCount);
        Assert.False(afterCancel.HasError);

        // Notification is not stuck: can be forwarded cleanly afterward.
        await coordinator.ProcessCapturedInternalAsync(notif, CancellationToken.None);
        Assert.Equal(1, coordinator.GetStatusSnapshot().ForwardedCount);
    }

    private sealed class FakeCaptureSource : INotificationCaptureEvents
    {
        public event EventHandler<CaptureStatusSnapshot>? StatusChanged { add { } remove { } }
        public event EventHandler<CapturedNotification>? NotificationCaptured { add { } remove { } }
        public CaptureEngineState CurrentState => CaptureEngineState.Running;
    }

    private sealed class AsyncHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            responder(request);
    }
}
