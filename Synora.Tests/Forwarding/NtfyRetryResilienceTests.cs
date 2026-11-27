using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using Synora.Configuration;
using Synora.Services;
using Synora.Tests.TestUtilities;

namespace Synora.Tests.Forwarding;

public sealed class NtfyRetryResilienceTests
{
    private static NtfySettings CreateSettings(
        NtfyAuthMode authMode = NtfyAuthMode.None,
        bool hasStoredToken = false) =>
        new(
            IsForwardingEnabled: true,
            ServerUrl: "https://ntfy.example.test",
            Topic: "synora-private-topic-42",
            AuthMode: authMode,
            HasStoredToken: hasStoredToken);

    [Fact]
    public async Task ImmediateSuccess_MakesSingleAttemptAndZeroDelays()
    {
        using var ws = new TestTempWorkspace();
        var delays = new List<TimeSpan>();
        int callCount = 0;

        var policy = new NtfyRetryPolicy(
            maxAttempts: 3,
            delayAsync: (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            });

        var handler = new SequenceHttpHandler(_ =>
        {
            callCount++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var service = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: policy);
        NtfyDeliveryResult result = await service.SendNotificationAsync(TestNotificationFactory.Create(1), CreateSettings());

        Assert.True(result.Success);
        Assert.Equal(1, callCount);
        Assert.Equal(1, result.AttemptCount);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task TemporaryNetworkFailureFollowedBySuccess_RetriesAndSucceeds()
    {
        using var ws = new TestTempWorkspace();
        var delays = new List<TimeSpan>();
        int callCount = 0;

        var policy = new NtfyRetryPolicy(
            maxAttempts: 3,
            delayAsync: (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            });

        var handler = new SequenceHttpHandler(_ =>
        {
            callCount++;
            if (callCount == 1)
            {
                throw new HttpRequestException("Simulated transient socket reset");
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var service = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: policy);
        NtfyDeliveryResult result = await service.SendNotificationAsync(TestNotificationFactory.Create(2), CreateSettings());

        Assert.True(result.Success);
        Assert.Equal(2, callCount);
        Assert.Equal(2, result.AttemptCount);
        Assert.Single(delays, TimeSpan.FromSeconds(1));
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]      // 408
    [InlineData(HttpStatusCode.TooManyRequests)]     // 429
    [InlineData(HttpStatusCode.InternalServerError)] // 500
    [InlineData(HttpStatusCode.BadGateway)]          // 502
    [InlineData(HttpStatusCode.ServiceUnavailable)]  // 503
    [InlineData(HttpStatusCode.GatewayTimeout)]      // 504
    public async Task RetryableHttpStatusFollowedBySuccess_RetriesAndDelivers(HttpStatusCode transientStatus)
    {
        using var ws = new TestTempWorkspace();
        var delays = new List<TimeSpan>();
        int callCount = 0;

        var policy = new NtfyRetryPolicy(
            maxAttempts: 3,
            delayAsync: (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            });

        var handler = new SequenceHttpHandler(_ =>
        {
            callCount++;
            return callCount == 1
                ? new HttpResponseMessage(transientStatus)
                : new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var service = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: policy);
        NtfyDeliveryResult result = await service.SendNotificationAsync(TestNotificationFactory.Create(3), CreateSettings());

        Assert.True(result.Success);
        Assert.Equal(2, callCount);
        Assert.Equal(2, result.AttemptCount);
        Assert.Single(delays, TimeSpan.FromSeconds(1));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]   // 400
    [InlineData(HttpStatusCode.Unauthorized)] // 401
    [InlineData(HttpStatusCode.Forbidden)]    // 403
    [InlineData(HttpStatusCode.NotFound)]     // 404
    public async Task PermanentHttpStatus_DoesNotRetry(HttpStatusCode permanentStatus)
    {
        using var ws = new TestTempWorkspace();
        var delays = new List<TimeSpan>();
        int callCount = 0;

        var policy = new NtfyRetryPolicy(
            maxAttempts: 3,
            delayAsync: (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            });

        var handler = new SequenceHttpHandler(_ =>
        {
            callCount++;
            return new HttpResponseMessage(permanentStatus);
        });

        using var service = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: policy);
        NtfyDeliveryResult result = await service.SendNotificationAsync(TestNotificationFactory.Create(4), CreateSettings());

        Assert.False(result.Success);
        Assert.Equal(NtfyFailureKind.Permanent, result.FailureKind);
        Assert.False(result.IsTransientFailure);
        Assert.Equal(1, callCount);
        Assert.Equal(1, result.AttemptCount);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task TlsAuthenticationFailure_ClassifiedAsPermanent_DoesNotRetry()
    {
        using var ws = new TestTempWorkspace();
        int callCount = 0;
        var policy = new NtfyRetryPolicy(maxAttempts: 3, delayAsync: (_, _) => Task.CompletedTask);

        var handler = new SequenceHttpHandler(_ =>
        {
            callCount++;
            throw new HttpRequestException("TLS handshake failed", new AuthenticationException("Invalid cert"));
        });

        using var service = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: policy);
        NtfyDeliveryResult result = await service.SendNotificationAsync(TestNotificationFactory.Create(5), CreateSettings());

        Assert.False(result.Success);
        Assert.Equal(NtfyFailureKind.Permanent, result.FailureKind);
        Assert.Equal(1, callCount);
    }

    [Fact]
    public async Task RetryExhaustion_EnforcesMaxAttemptsAndExponentialDelaySequence_1sThen2s()
    {
        using var ws = new TestTempWorkspace();
        var delays = new List<TimeSpan>();
        int callCount = 0;

        var policy = new NtfyRetryPolicy(
            maxAttempts: 3,
            initialRetryDelay: TimeSpan.FromSeconds(1),
            maxRetryDelay: TimeSpan.FromSeconds(15),
            delayAsync: (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            });

        var handler = new SequenceHttpHandler(_ =>
        {
            callCount++;
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });

        using var service = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: policy);
        NtfyDeliveryResult result = await service.SendNotificationAsync(TestNotificationFactory.Create(6), CreateSettings());

        Assert.False(result.Success);
        Assert.True(result.IsTransientFailure);
        Assert.Equal(NtfyFailureKind.Retryable, result.FailureKind);
        Assert.Equal(3, callCount);
        Assert.Equal(3, result.AttemptCount);
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], delays);
        Assert.Contains("retry exhausted after 3/3 attempts", ws.ReadLogText());
    }

    [Fact]
    public async Task RetryAfterHeader_DeltaAndDate_AreRespectedAndCappedAtMaxDelay()
    {
        using var ws = new TestTempWorkspace();
        var delays = new List<TimeSpan>();
        var fixedNow = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        int callCount = 0;

        var policy = new NtfyRetryPolicy(
            maxAttempts: 3,
            initialRetryDelay: TimeSpan.FromSeconds(1),
            maxRetryDelay: TimeSpan.FromSeconds(15),
            delayAsync: (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            },
            utcNowProvider: () => fixedNow);

        var handler = new SequenceHttpHandler(_ =>
        {
            callCount++;
            if (callCount == 1)
            {
                var r1 = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                r1.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(4));
                return r1;
            }

            if (callCount == 2)
            {
                var r2 = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                // Excessive server Retry-After (1 hour) must be clamped to MaxRetryDelay (15s).
                r2.Headers.RetryAfter = new RetryConditionHeaderValue(fixedNow.AddHours(1));
                return r2;
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var service = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: policy);
        NtfyDeliveryResult result = await service.SendNotificationAsync(TestNotificationFactory.Create(7), CreateSettings());

        Assert.True(result.Success);
        Assert.Equal(3, callCount);
        Assert.Equal([TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(15)], delays);
    }

    [Fact]
    public async Task CancellationDuringRetryDelay_StopsPromptlyAndIsClassifiedAsCanceled()
    {
        using var ws = new TestTempWorkspace();
        using var cts = new CancellationTokenSource();
        int callCount = 0;

        var policy = new NtfyRetryPolicy(
            maxAttempts: 3,
            delayAsync: (_, token) =>
            {
                cts.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            });

        var handler = new SequenceHttpHandler(_ =>
        {
            callCount++;
            return new HttpResponseMessage(HttpStatusCode.BadGateway);
        });

        using var service = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: policy);
        NtfyDeliveryResult result = await service.SendNotificationAsync(
            TestNotificationFactory.Create(8),
            CreateSettings(),
            cancellationToken: cts.Token);

        Assert.False(result.Success);
        Assert.True(result.IsCanceled);
        Assert.Equal(NtfyFailureKind.Canceled, result.FailureKind);
        Assert.Equal(1, callCount);

        string log = ws.ReadLogText();
        Assert.Contains("retry delay canceled", log);
        Assert.DoesNotContain("retry exhausted", log);
    }

    [Fact]
    public async Task CancellationBeforeSubsequentAttempt_PreventsNextHttpCall()
    {
        using var ws = new TestTempWorkspace();
        using var cts = new CancellationTokenSource();
        int callCount = 0;

        var policy = new NtfyRetryPolicy(
            maxAttempts: 3,
            delayAsync: (_, _) =>
            {
                // Cancel just as delay finishes, before the next loop iteration begins.
                cts.Cancel();
                return Task.CompletedTask;
            });

        var handler = new SequenceHttpHandler(_ =>
        {
            callCount++;
            return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        });

        using var service = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: policy);
        NtfyDeliveryResult result = await service.SendNotificationAsync(
            TestNotificationFactory.Create(9),
            CreateSettings(),
            cancellationToken: cts.Token);

        Assert.True(result.IsCanceled);
        Assert.Equal(1, callCount);
        Assert.Contains("canceled before attempt 2/3", ws.ReadLogText());
    }

    [Fact]
    public async Task RetryDiagnostics_LogSafeMetadataOnly_NeverTitleBodyTopicOrBearerToken()
    {
        using var ws = new TestTempWorkspace();
        var policy = new NtfyRetryPolicy(maxAttempts: 3, delayAsync: (_, _) => Task.CompletedTask);
        var handler = new SequenceHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        using var service = new NtfyDeliveryService(ws.Logger, handler, retryPolicy: policy);
        var settings = CreateSettings(NtfyAuthMode.BearerToken, hasStoredToken: true);
        const string secretToken = "tk_super_secret_retry_token_999";
        var notif = TestNotificationFactory.Create(
            10,
            title: "ConfidentialBankSubject",
            body: "OneTimePasscode_847291");

        await service.SendNotificationAsync(notif, settings, secretToken);

        string log = ws.ReadLogText();
        Assert.Contains("Scheduling retry (attempt 2/3)", log);
        Assert.Contains("retry exhausted after 3/3 attempts", log);
        Assert.DoesNotContain(secretToken, log);
        Assert.DoesNotContain("ConfidentialBankSubject", log);
        Assert.DoesNotContain("OneTimePasscode_847291", log);
        Assert.DoesNotContain("synora-private-topic-42", log);
    }

    private sealed class SequenceHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
