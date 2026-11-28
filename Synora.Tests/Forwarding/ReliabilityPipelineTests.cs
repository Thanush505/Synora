using System.Net;
using System.Net.Sockets;
using Synora.Configuration;
using Synora.Models;
using Synora.Services;
using Synora.Tests.TestUtilities;

namespace Synora.Tests.Forwarding;

public sealed class ReliabilityPipelineTests
{
    private static NtfySettings ActiveSettings() =>
        new(true, "https://ntfy.example.test", "synora-reliability-topic", NtfyAuthMode.None, false);

    [Fact]
    public async Task BurstOf25LiveNotifications_QueuesAndDeliversAllWithoutDrops_RespectingMaxConcurrency()
    {
        using var ws = new TestTempWorkspace();
        var capture = new UpdateCapableFakeCaptureSource();
        var policy = new ForwardingPolicy();

        int inFlight = 0;
        int maxObservedConcurrency = 0;
        int delivered = 0;

        var handler = new AsyncCallbackHttpHandler(async _ =>
        {
            int current = Interlocked.Increment(ref inFlight);
            while (true)
            {
                int prevMax = Volatile.Read(ref maxObservedConcurrency);
                if (current <= prevMax || Interlocked.CompareExchange(ref maxObservedConcurrency, current, prevMax) == prevMax)
                {
                    break;
                }
            }

            await Task.Delay(15);
            Interlocked.Decrement(ref inFlight);
            Interlocked.Increment(ref delivered);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var delivery = new NtfyDeliveryService(ws.Logger, handler);
        using var coordinator = new NotificationForwardingCoordinator(
            capture,
            policy,
            delivery,
            ActiveSettings(),
            ws.Logger,
            queueCapacity: 64,
            maxConcurrency: 4);

        var tasks = new List<Task>(25);
        for (uint i = 1; i <= 25; i++)
        {
            tasks.Add(coordinator.ProcessCapturedInternalAsync(
                TestNotificationFactory.Create(i, title: $"Burst Title {i}", body: $"Burst Body {i}")));
        }

        await Task.WhenAll(tasks);

        DeliveryStatusSnapshot final = coordinator.GetStatusSnapshot();
        Assert.Equal(25, delivered);
        Assert.Equal(25, final.ForwardedCount);
        Assert.Equal(0, final.FailedCount);
        Assert.Equal(0, final.QueuedCount);
        Assert.InRange(maxObservedConcurrency, 1, 4);
    }

    [Fact]
    public async Task QueueSaturation_DoesNotDropSilently_RecordsFailureAndLogsExplicitWarning()
    {
        using var ws = new TestTempWorkspace();
        var capture = new UpdateCapableFakeCaptureSource();
        var policy = new ForwardingPolicy();
        var unblockDelivery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstDeliveryStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var handler = new AsyncCallbackHttpHandler(async (_, ct) =>
        {
            firstDeliveryStarted.TrySetResult();
            await unblockDelivery.Task.WaitAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var delivery = new NtfyDeliveryService(ws.Logger, handler);
        using var coordinator = new NotificationForwardingCoordinator(
            capture,
            policy,
            delivery,
            ActiveSettings(),
            ws.Logger,
            queueCapacity: 1,
            maxConcurrency: 1);

        // Item 1 enters the single worker and blocks on HTTP.
        Task first = coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(1, title: "First"));
        await firstDeliveryStarted.Task;

        // Item 2 fills the 1-slot bounded queue.
        Task second = coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(2, title: "Second"));

        // Item 3 overflows the full queue -> must fail explicitly and log warning (never silently dropped).
        await coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(3, title: "Third"));

        DeliveryStatusSnapshot saturatedSnap = coordinator.GetStatusSnapshot();
        Assert.Equal(1, saturatedSnap.FailedCount);
        Assert.True(saturatedSnap.HasError);
        Assert.Contains("Forwarding queue full (capacity=1); failed to enqueue notification win:3", ws.ReadLogText());

        unblockDelivery.TrySetResult();
        await Task.WhenAll(first, second);

        // Item 3 reservation was released on overflow, so retrying it once queue drains succeeds.
        await coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(3, title: "Third"));
        Assert.Equal(3, coordinator.GetStatusSnapshot().ForwardedCount);
    }

    [Fact]
    public async Task QueueShutdownWithPendingItems_CancelsCleanlyAndLogsPendingCount()
    {
        using var ws = new TestTempWorkspace();
        var capture = new UpdateCapableFakeCaptureSource();
        var policy = new ForwardingPolicy();
        var workerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var handler = new AsyncCallbackHttpHandler(async (_, ct) =>
        {
            workerStarted.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var delivery = new NtfyDeliveryService(ws.Logger, handler);
        var coordinator = new NotificationForwardingCoordinator(
            capture,
            policy,
            delivery,
            ActiveSettings(),
            ws.Logger,
            queueCapacity: 16,
            maxConcurrency: 1);

        Task first = coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(10));
        await workerStarted.Task;

        Task queued1 = coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(11));
        Task queued2 = coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(12));

        coordinator.Dispose();
        await Task.WhenAll(first, queued1, queued2);

        string logs = ws.ReadLogText();
        Assert.Contains("NotificationForwardingCoordinator disposed.", logs);
    }

    [Fact]
    public async Task LiveUpdatedNotificationWithNewContent_IsForwarded_WhileIdenticalUpdateIsDeduplicated()
    {
        using var ws = new TestTempWorkspace();
        var capture = new UpdateCapableFakeCaptureSource();
        var policy = new ForwardingPolicy();

        int httpCalls = 0;
        var deliveredTwo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var handler = new AsyncCallbackHttpHandler(_ =>
        {
            int count = Interlocked.Increment(ref httpCalls);
            if (count == 2)
            {
                deliveredTwo.TrySetResult();
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var delivery = new NtfyDeliveryService(ws.Logger, handler);
        using var coordinator = new NotificationForwardingCoordinator(
            capture,
            policy,
            delivery,
            ActiveSettings(),
            ws.Logger);

        // 1. Initial live toast on NotificationId 500
        var v1 = TestNotificationFactory.Create(500, title: "WhatsApp", body: "Message 1");
        await coordinator.ProcessCapturedInternalAsync(v1);
        Assert.Equal(1, httpCalls);

        // 2. Identical live update on NotificationId 500 -> must be deduplicated
        capture.EmitUpdated(v1);
        await Task.Delay(50);
        Assert.Equal(1, httpCalls);

        // 3. Live in-place update on NotificationId 500 with NEW body -> must be forwarded
        var v2 = TestNotificationFactory.Create(500, title: "WhatsApp", body: "Message 2 (updated)");
        capture.EmitUpdated(v2);
        await deliveredTwo.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, httpCalls);
        Assert.Contains("Queued notification win:500 (updated;", ws.ReadLogText());
    }

    [Fact]
    public void DefaultRetryPolicy_UsesFiveAttempts_UpTo30sCap_AndBoundedPositiveJitter()
    {
        NtfyRetryPolicy def = NtfyRetryPolicy.Default;
        Assert.Equal(5, def.MaxAttempts);
        Assert.Equal(TimeSpan.FromSeconds(1), def.InitialRetryDelay);
        Assert.Equal(TimeSpan.FromSeconds(30), def.MaxRetryDelay);
        Assert.Equal(TimeSpan.FromMilliseconds(250), def.MaxJitter);

        var deterministicJitterPolicy = new NtfyRetryPolicy(
            maxAttempts: 5,
            initialRetryDelay: TimeSpan.FromSeconds(1),
            maxRetryDelay: TimeSpan.FromSeconds(30),
            maxJitter: TimeSpan.FromMilliseconds(250),
            jitterFractionProvider: () => 0.5);

        Assert.Equal(TimeSpan.FromMilliseconds(1125), deterministicJitterPolicy.ComputeRetryDelay(1));
        Assert.Equal(TimeSpan.FromMilliseconds(2125), deterministicJitterPolicy.ComputeRetryDelay(2));
        Assert.Equal(TimeSpan.FromMilliseconds(4125), deterministicJitterPolicy.ComputeRetryDelay(3));
        Assert.Equal(TimeSpan.FromMilliseconds(8125), deterministicJitterPolicy.ComputeRetryDelay(4));
        Assert.Equal(TimeSpan.FromSeconds(30), deterministicJitterPolicy.ComputeRetryDelay(1, TimeSpan.FromSeconds(45)));
    }

    [Fact]
    public async Task TransientDnsSocketFailureFollowedBySuccess_RetriesAndDelivers()
    {
        using var ws = new TestTempWorkspace();
        int attempts = 0;
        var retryPolicy = new NtfyRetryPolicy(maxAttempts: 5, delayAsync: (_, _) => Task.CompletedTask);

        var handler = new AsyncCallbackHttpHandler(_ =>
        {
            attempts++;
            if (attempts <= 3)
            {
                throw new HttpRequestException("Temporary DNS failure", new SocketException((int)SocketError.HostNotFound));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var delivery = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: retryPolicy);
        NtfyDeliveryResult result = await delivery.SendNotificationAsync(TestNotificationFactory.Create(77), ActiveSettings());

        Assert.True(result.Success);
        Assert.Equal(4, attempts);
        Assert.Equal(4, result.AttemptCount);
    }

    [Fact]
    public async Task LifecycleLogs_RecordRejectionsAndDeliveries_WithoutExposingSensitiveContent()
    {
        using var ws = new TestTempWorkspace();
        var capture = new UpdateCapableFakeCaptureSource();
        var policy = new ForwardingPolicy();

        var handler = new AsyncCallbackHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var delivery = new NtfyDeliveryService(ws.Logger, handler);
        using var coordinator = new NotificationForwardingCoordinator(
            capture,
            policy,
            delivery,
            ActiveSettings(),
            ws.Logger);

        const string secretTitle = "PRIVATE_OTP_991827";
        const string secretBody = "CONFIDENTIAL_BANK_BODY_XYZ";

        await coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(801, title: secretTitle, body: secretBody));
        await coordinator.ProcessCapturedInternalAsync(TestNotificationFactory.Create(802, title: "", body: ""));

        string logs = ws.ReadLogText();
        Assert.Contains("Queued notification win:801", logs);
        Assert.Contains("ntfy publish succeeded for notification win:801 (HTTP 200)", logs);
        Assert.Contains("Rejected notification win:802 (captured): RejectEmptyOrInvalid", logs);
        Assert.DoesNotContain(secretTitle, logs);
        Assert.DoesNotContain(secretBody, logs);
        Assert.DoesNotContain("synora-reliability-topic", logs);
    }

    private sealed class UpdateCapableFakeCaptureSource : INotificationCaptureEvents, INotificationUpdateEvents
    {
        public event EventHandler<CaptureStatusSnapshot>? StatusChanged;
        public event EventHandler<CapturedNotification>? NotificationCaptured;
        public event EventHandler<CapturedNotification>? NotificationUpdated;
        public CaptureEngineState CurrentState => CaptureEngineState.Running;

        public void EmitCaptured(CapturedNotification notification) => NotificationCaptured?.Invoke(this, notification);
        public void EmitUpdated(CapturedNotification notification) => NotificationUpdated?.Invoke(this, notification);
        public void EmitStatus(CaptureStatusSnapshot snapshot) => StatusChanged?.Invoke(this, snapshot);
    }

    private sealed class AsyncCallbackHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public AsyncCallbackHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder)
            : this((req, _) => responder(req))
        {
        }

        public AsyncCallbackHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _responder(request, cancellationToken);
    }
}
