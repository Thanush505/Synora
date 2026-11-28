using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Synora.Relay.Delivery;
using Synora.Relay.Models;

namespace Synora.Relay.Tests;

public sealed class RelayEndpointsAndSecurityTests : IDisposable
{
    private readonly string _tempDir;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly List<string> _capturedLogs = [];

    public RelayEndpointsAndSecurityTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SynoraRelayTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Relay:StorageFilePath"] = Path.Combine(_tempDir, "relay-test-state.json"),
                    ["Relay:MaxPayloadBytes"] = "3584",
                    ["Relay:PairingTtlSeconds"] = "300",
                    ["Relay:MaxPairingAttempts"] = "3"
                });
            });

            builder.ConfigureServices(services =>
            {
                services.AddLogging(logging =>
                {
                    logging.ClearProviders();
                    logging.AddProvider(new CapturingLoggerProvider(_capturedLogs));
                });
            });
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    [Fact]
    public async Task HealthEndpoint_ReturnsHealthyWithMockProvider()
    {
        using HttpClient client = _factory.CreateClient();
        HttpResponseMessage resp = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        string body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("healthy", body);
        Assert.Contains("MockDownstream", body);
    }

    [Fact]
    public async Task FullPairingAndNotificationIngestionFlow_WorksAndNeverLogsSecretsOrContent()
    {
        using HttpClient client = _factory.CreateClient();

        // 1. Register Windows device
        HttpResponseMessage regResp = await client.PostAsJsonAsync(
            "/api/v1/devices/register",
            new RegisterDeviceRequest("Test-Win-PC", RelayDeviceType.Windows));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        RegisterDeviceResponse? winDevice = await regResp.Content.ReadFromJsonAsync<RegisterDeviceResponse>();
        Assert.NotNull(winDevice);

        // 2. Initiate pairing
        using var initReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairing/initiate")
        {
            Content = JsonContent.Create(new InitiatePairingRequest(300))
        };
        initReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", winDevice!.AccessToken);
        HttpResponseMessage initResp = await client.SendAsync(initReq);
        Assert.Equal(HttpStatusCode.OK, initResp.StatusCode);
        InitiatePairingResponse? session = await initResp.Content.ReadFromJsonAsync<InitiatePairingResponse>();
        Assert.NotNull(session);

        // 3. Complete pairing from iPhone with single-use token
        HttpResponseMessage completeResp = await client.PostAsJsonAsync(
            "/api/v1/pairing/complete",
            new CompletePairingRequest(session!.PairingSessionId, session.PairingToken, null, "Test-iPhone", "mock-apns-tok"));
        Assert.Equal(HttpStatusCode.OK, completeResp.StatusCode);
        CompletePairingResponse? paired = await completeResp.Content.ReadFromJsonAsync<CompletePairingResponse>();
        Assert.NotNull(paired);
        Assert.Equal(winDevice.DeviceId, paired!.PairedWindowsDeviceId);

        // 4. Single-use token replay rejected
        HttpResponseMessage replayResp = await client.PostAsJsonAsync(
            "/api/v1/pairing/complete",
            new CompletePairingRequest(session.PairingSessionId, session.PairingToken, null, "Attacker-iPhone"));
        Assert.Equal(HttpStatusCode.Conflict, replayResp.StatusCode);

        // 5. Ingest valid Protocol v1 notification
        const string secretTitle = "PrivateBankAlert_9911";
        const string secretBody = "SensitiveVerificationCode_7744";
        var payload = new NotificationProtocolV1Dto(
            ProtocolVersion: "1",
            MessageId: "msg-e2e-001",
            NotificationId: "win:1001",
            Source: new NotificationSourceDto("Contoso.Bank!App", "Contoso Bank"),
            Content: new NotificationContentDto(secretTitle, secretBody),
            Timestamps: new NotificationTimestampsDto(
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow.AddHours(1)),
            Delivery: new NotificationDeliveryDto("windows-live", winDevice.DeviceId));

        using var ingestReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/notifications")
        {
            Content = JsonContent.Create(payload)
        };
        ingestReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", winDevice.AccessToken);
        HttpResponseMessage ingestResp = await client.SendAsync(ingestReq);
        Assert.Equal(HttpStatusCode.Accepted, ingestResp.StatusCode);

        // 6. Duplicate messageId is idempotently ignored
        using var dupReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/notifications")
        {
            Content = JsonContent.Create(payload)
        };
        dupReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", winDevice.AccessToken);
        HttpResponseMessage dupResp = await client.SendAsync(dupReq);
        Assert.Equal(HttpStatusCode.OK, dupResp.StatusCode);
        NotificationIngestResponse? dupBody = await dupResp.Content.ReadFromJsonAsync<NotificationIngestResponse>();
        Assert.True(dupBody!.IsDuplicate);

        // Verify mock downstream received exactly 1 delivery
        var mockProvider = (MockDownstreamDeliveryProvider)_factory.Services.GetRequiredService<IDownstreamDeliveryProvider>();
        Assert.Single(mockProvider.DispatchedRecords);

        // Privacy audit: no notification title/body or Bearer tokens in logs
        string allLogs = string.Join("\n", _capturedLogs);
        Assert.DoesNotContain(secretTitle, allLogs);
        Assert.DoesNotContain(secretBody, allLogs);
        Assert.DoesNotContain(winDevice.AccessToken, allLogs);
        Assert.DoesNotContain(paired.AccessToken, allLogs);
        Assert.DoesNotContain(session.PairingToken, allLogs);
    }

    [Fact]
    public async Task PairingAttemptLimit_LocksOutSessionAfterMaxFailures()
    {
        using HttpClient client = _factory.CreateClient();
        HttpResponseMessage regResp = await client.PostAsJsonAsync("/api/v1/devices/register", new RegisterDeviceRequest("PC", RelayDeviceType.Windows));
        RegisterDeviceResponse? win = await regResp.Content.ReadFromJsonAsync<RegisterDeviceResponse>();

        using var initReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairing/initiate")
        {
            Content = JsonContent.Create(new InitiatePairingRequest())
        };
        initReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win!.AccessToken);
        InitiatePairingResponse? session = await (await client.SendAsync(initReq)).Content.ReadFromJsonAsync<InitiatePairingResponse>();

        for (int i = 0; i < 3; i++)
        {
            HttpResponseMessage bad = await client.PostAsJsonAsync(
                "/api/v1/pairing/complete",
                new CompletePairingRequest(session!.PairingSessionId, "wrong-token-value-1234567890", null, "iPhone"));
            Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        }

        // 4th attempt even with real token must fail because session is LockedOut
        HttpResponseMessage locked = await client.PostAsJsonAsync(
            "/api/v1/pairing/complete",
            new CompletePairingRequest(session!.PairingSessionId, session.PairingToken, null, "iPhone"));
        Assert.Equal(HttpStatusCode.Conflict, locked.StatusCode);
    }

    [Fact]
    public async Task RevocationAndAuthorizationAndPayloadValidation_EnforcedStrictly()
    {
        using HttpClient client = _factory.CreateClient();

        // Unauthenticated notification rejected
        HttpResponseMessage unauth = await client.PostAsJsonAsync("/api/v1/notifications", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // Register & pair
        RegisterDeviceResponse? win = await (await client.PostAsJsonAsync(
            "/api/v1/devices/register", new RegisterDeviceRequest("PC", RelayDeviceType.Windows)))
            .Content.ReadFromJsonAsync<RegisterDeviceResponse>();

        using var initReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairing/initiate")
        {
            Content = JsonContent.Create(new InitiatePairingRequest())
        };
        initReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win!.AccessToken);
        InitiatePairingResponse? session = await (await client.SendAsync(initReq)).Content.ReadFromJsonAsync<InitiatePairingResponse>();

        CompletePairingResponse? ios = await (await client.PostAsJsonAsync(
            "/api/v1/pairing/complete",
            new CompletePairingRequest(session!.PairingSessionId, session.PairingToken, null, "iPhone")))
            .Content.ReadFromJsonAsync<CompletePairingResponse>();

        // iOS token cannot publish Windows notifications (scope enforcement -> 403 Forbidden)
        using var iosPublish = new HttpRequestMessage(HttpMethod.Post, "/api/v1/notifications")
        {
            Content = new StringContent("{\"protocolVersion\":\"1\"}", Encoding.UTF8, "application/json")
        };
        iosPublish.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ios!.AccessToken);
        HttpResponseMessage iosResp = await client.SendAsync(iosPublish);
        Assert.Equal(HttpStatusCode.Forbidden, iosResp.StatusCode);

        // Oversized payload rejected with 413
        string huge = new('A', 4000);
        using var bigReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/notifications")
        {
            Content = new StringContent($"{{\"protocolVersion\":\"1\",\"messageId\":\"m1\",\"notificationId\":\"n1\",\"content\":{{\"body\":\"{huge}\"}}}}", Encoding.UTF8, "application/json")
        };
        bigReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win.AccessToken);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.SendAsync(bigReq)).StatusCode);

        // Expired notification rejected with 400
        var expired = new NotificationProtocolV1Dto(
            "1", "m-exp", "win:9",
            new NotificationSourceDto("App", "App"),
            new NotificationContentDto("T", "B"),
            new NotificationTimestampsDto(DateTimeOffset.UtcNow.AddHours(-2), DateTimeOffset.UtcNow.AddHours(-2), DateTimeOffset.UtcNow.AddHours(-1)),
            new NotificationDeliveryDto("windows-live", win.DeviceId));
        using var expReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/notifications") { Content = JsonContent.Create(expired) };
        expReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win.AccessToken);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(expReq)).StatusCode);

        // Revoke Windows device -> subsequent calls return 401
        using var revokeReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/devices/{win.DeviceId}/revoke");
        revokeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(revokeReq)).StatusCode);

        using var afterRevoke = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairing/initiate")
        {
            Content = JsonContent.Create(new InitiatePairingRequest())
        };
        afterRevoke.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(afterRevoke)).StatusCode);
    }

    [Fact]
    public async Task PairingExpirationAndRateLimiting_EnforcedCorrectly()
    {
        using HttpClient client = _factory.CreateClient();
        RegisterDeviceResponse? win = await (await client.PostAsJsonAsync(
            "/api/v1/devices/register", new RegisterDeviceRequest("PC", RelayDeviceType.Windows)))
            .Content.ReadFromJsonAsync<RegisterDeviceResponse>();

        // Create short-lived 1-second pairing session and let it expire
        using var initReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairing/initiate")
        {
            Content = JsonContent.Create(new InitiatePairingRequest(TtlSeconds: 1))
        };
        initReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win!.AccessToken);
        InitiatePairingResponse? session = await (await client.SendAsync(initReq)).Content.ReadFromJsonAsync<InitiatePairingResponse>();

        await Task.Delay(1200);

        HttpResponseMessage expiredResp = await client.PostAsJsonAsync(
            "/api/v1/pairing/complete",
            new CompletePairingRequest(session!.PairingSessionId, session.PairingToken, null, "iPhone"));
        Assert.Equal(HttpStatusCode.BadRequest, expiredResp.StatusCode);

        // Rate limit check on pairing endpoint (PermitLimit = 15 / min)
        bool sawRateLimit = false;
        for (int i = 0; i < 20; i++)
        {
            HttpResponseMessage r = await client.PostAsJsonAsync(
                "/api/v1/pairing/complete",
                new CompletePairingRequest("nonexistent-session", "token-123456789012345678901234567890", null, "iPhone"));
            if (r.StatusCode == HttpStatusCode.TooManyRequests)
            {
                sawRateLimit = true;
                break;
            }
        }

        Assert.True(sawRateLimit);
    }

    [Fact]
    public async Task CancelPairing_PairedSummary_AndTokenRotation_EnforceOwnershipAndInvalidateOldTokens()
    {
        using HttpClient client = _factory.CreateClient();

        RegisterDeviceResponse? win = await (await client.PostAsJsonAsync(
            "/api/v1/devices/register", new RegisterDeviceRequest("Win-PC", RelayDeviceType.Windows)))
            .Content.ReadFromJsonAsync<RegisterDeviceResponse>();

        // Initiate and then cancel pairing
        using var initReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairing/initiate")
        {
            Content = JsonContent.Create(new InitiatePairingRequest())
        };
        initReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win!.AccessToken);
        InitiatePairingResponse? s1 = await (await client.SendAsync(initReq)).Content.ReadFromJsonAsync<InitiatePairingResponse>();

        using var cancelReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/pairing/{s1!.PairingSessionId}/cancel");
        cancelReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(cancelReq)).StatusCode);

        // Canceled session cannot be completed by iPhone
        HttpResponseMessage completeCanceled = await client.PostAsJsonAsync(
            "/api/v1/pairing/complete",
            new CompletePairingRequest(s1.PairingSessionId, s1.PairingToken, null, "iPhone"));
        Assert.Equal(HttpStatusCode.Conflict, completeCanceled.StatusCode);

        // Rotate token and verify old token is immediately rejected
        using var rotateReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/devices/{win.DeviceId}/rotate-token");
        rotateReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win.AccessToken);
        HttpResponseMessage rotateResp = await client.SendAsync(rotateReq);
        Assert.Equal(HttpStatusCode.OK, rotateResp.StatusCode);
        RotateTokenResponse? rotated = await rotateResp.Content.ReadFromJsonAsync<RotateTokenResponse>();

        using var oldTokenReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/devices/paired");
        oldTokenReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(oldTokenReq)).StatusCode);

        using var newTokenReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/devices/paired");
        newTokenReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rotated!.AccessToken);
        HttpResponseMessage pairedResp = await client.SendAsync(newTokenReq);
        Assert.Equal(HttpStatusCode.OK, pairedResp.StatusCode);
        PairedDeviceSummaryResponse? summary = await pairedResp.Content.ReadFromJsonAsync<PairedDeviceSummaryResponse>();
        Assert.False(summary!.IsPaired);
    }

    [Fact]
    public void JsonFileRelayStore_CorruptedFileBackedUp_AndAuditStorageBounded()
    {
        string dir = Path.Combine(Path.GetTempPath(), "SynoraCorruptTest", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string statePath = Path.Combine(dir, "relay-state.json");
            File.WriteAllText(statePath, "{ corrupted partial write");

            var store = new Synora.Relay.Storage.JsonFileRelayStore(statePath);
            Assert.True(File.Exists($"{statePath}.corrupt"));
            Assert.Empty(store.GetRecentDeliveries());

            for (int i = 0; i < 150; i++)
            {
                store.TryRecordDeliveryIfNew(
                    new DeliveryAuditRecord($"m-{i}", $"win:{i}", "win-1", "ios-1", "Accepted", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(1)),
                    maxRecords: 100);
            }

            Assert.Equal(100, store.GetRecentDeliveries().Count);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task ManualCodePairing_UsesHashedLookup_AndRegistrationRateLimitEnforced()
    {
        using HttpClient client = _factory.CreateClient();
        RegisterDeviceResponse? win = await (await client.PostAsJsonAsync(
            "/api/v1/devices/register", new RegisterDeviceRequest("PC-Code", RelayDeviceType.Windows)))
            .Content.ReadFromJsonAsync<RegisterDeviceResponse>();

        using var initReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairing/initiate")
        {
            Content = JsonContent.Create(new InitiatePairingRequest())
        };
        initReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win!.AccessToken);
        InitiatePairingResponse? session = await (await client.SendAsync(initReq)).Content.ReadFromJsonAsync<InitiatePairingResponse>();

        // Plaintext manual code must not appear in persisted state file
        string stateFile = Path.Combine(_tempDir, "relay-test-state.json");
        Assert.DoesNotContain(session!.ManualCode, File.ReadAllText(stateFile));

        // Completing via manual code succeeds (case-insensitive)
        HttpResponseMessage complete = await client.PostAsJsonAsync(
            "/api/v1/pairing/complete",
            new CompletePairingRequest(null, null, session.ManualCode.ToLowerInvariant(), "iPhone-Code"));
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);

        // Registration rate limit (10/min) triggers 429 on burst
        bool saw429 = false;
        for (int i = 0; i < 15; i++)
        {
            HttpResponseMessage r = await client.PostAsJsonAsync(
                "/api/v1/devices/register",
                new RegisterDeviceRequest($"Burst-{i}", RelayDeviceType.Windows));
            if (r.StatusCode == HttpStatusCode.TooManyRequests)
            {
                saw429 = true;
                break;
            }
        }
        Assert.True(saw429);
    }

    [Fact]
    public async Task ProductionHttpsEnforcement_RejectsPlaintextWith426_AndAcceptsTrustedLoopbackForwardedHttps()
    {
        string dir = Path.Combine(Path.GetTempPath(), "SynoraProdHttpsTest", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using WebApplicationFactory<Program> prodFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, cfg) =>
                {
                    cfg.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Relay:StorageFilePath"] = Path.Combine(dir, "prod-state.json"),
                        ["Relay:AllowInsecureHttpForDevelopment"] = "false",
                        ["Relay:TrustedProxyCidrs"] = "172.30.240.2/32,invalid-cidr-ignored"
                    });
                });
            });

            using HttpClient httpClient = prodFactory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("http://localhost")
            });

            // Direct plaintext HTTP rejected with 426 Upgrade Required
            HttpResponseMessage plainResp = await httpClient.GetAsync("/health");
            Assert.Equal((HttpStatusCode)426, plainResp.StatusCode);

            // Reverse-proxied HTTPS via X-Forwarded-Proto: https succeeds
            using var proxiedReq = new HttpRequestMessage(HttpMethod.Get, "/health");
            proxiedReq.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            HttpResponseMessage proxiedResp = await httpClient.SendAsync(proxiedReq);
            Assert.Equal(HttpStatusCode.OK, proxiedResp.StatusCode);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task RePairing_AutomaticallyRevokesDisplacedIosPeer()
    {
        using HttpClient client = _factory.CreateClient();
        RegisterDeviceResponse? win = await (await client.PostAsJsonAsync(
            "/api/v1/devices/register", new RegisterDeviceRequest("Win-PC", RelayDeviceType.Windows)))
            .Content.ReadFromJsonAsync<RegisterDeviceResponse>();

        // Pair iPhone A
        using var initA = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairing/initiate") { Content = JsonContent.Create(new InitiatePairingRequest()) };
        initA.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win!.AccessToken);
        InitiatePairingResponse? sA = await (await client.SendAsync(initA)).Content.ReadFromJsonAsync<InitiatePairingResponse>();

        CompletePairingResponse? iosA = await (await client.PostAsJsonAsync(
            "/api/v1/pairing/complete",
            new CompletePairingRequest(sA!.PairingSessionId, sA.PairingToken, null, "iPhone-A")))
            .Content.ReadFromJsonAsync<CompletePairingResponse>();

        // Pair replacement iPhone B
        using var initB = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairing/initiate") { Content = JsonContent.Create(new InitiatePairingRequest()) };
        initB.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win.AccessToken);
        InitiatePairingResponse? sB = await (await client.SendAsync(initB)).Content.ReadFromJsonAsync<InitiatePairingResponse>();

        CompletePairingResponse? iosB = await (await client.PostAsJsonAsync(
            "/api/v1/pairing/complete",
            new CompletePairingRequest(sB!.PairingSessionId, sB.PairingToken, null, "iPhone-B")))
            .Content.ReadFromJsonAsync<CompletePairingResponse>();

        // Displaced iPhone A must now be revoked (401 Unauthorized) and unable to revoke Windows
        using var staleSummary = new HttpRequestMessage(HttpMethod.Get, "/api/v1/devices/paired");
        staleSummary.Headers.Authorization = new AuthenticationHeaderValue("Bearer", iosA!.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(staleSummary)).StatusCode);

        using var staleRevokeWin = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/devices/{win.DeviceId}/revoke");
        staleRevokeWin.Headers.Authorization = new AuthenticationHeaderValue("Bearer", iosA.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(staleRevokeWin)).StatusCode);

        // Replacement iPhone B remains active and paired
        using var activeSummary = new HttpRequestMessage(HttpMethod.Get, "/api/v1/devices/paired");
        activeSummary.Headers.Authorization = new AuthenticationHeaderValue("Bearer", iosB!.AccessToken);
        PairedDeviceSummaryResponse? summaryB = await (await client.SendAsync(activeSummary)).Content.ReadFromJsonAsync<PairedDeviceSummaryResponse>();
        Assert.True(summaryB!.IsPaired);
    }

    [Fact]
    public async Task TransientDownstreamFailure_ReleasesRelayDedupReservation_SoClientRetrySucceeds()
    {
        string dir = Path.Combine(Path.GetTempPath(), "SynoraTransientDedupTest", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        int downstreamAttempts = 0;

        try
        {
            using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, cfg) =>
                {
                    cfg.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Relay:StorageFilePath"] = Path.Combine(dir, "state.json")
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.AddSingleton<IDownstreamDeliveryProvider>(new FlakyDownstreamProvider(() =>
                    {
                        int n = Interlocked.Increment(ref downstreamAttempts);
                        return n == 1
                            ? new DownstreamDeliveryOutcome(false, "APNs", "Simulated APNs 503", IsTransientError: true, DeliveryStateKind.Failed, DownstreamErrorCategory.ServiceUnavailable, 503)
                            : new DownstreamDeliveryOutcome(true, "APNs", "Accepted by APNs (HTTP 200).", false, DeliveryStateKind.AcceptedByApns, DownstreamErrorCategory.None, 200);
                    }));
                });
            });

            using HttpClient client = factory.CreateClient();
            RegisterDeviceResponse? win = await (await client.PostAsJsonAsync(
                "/api/v1/devices/register", new RegisterDeviceRequest("PC", RelayDeviceType.Windows)))
                .Content.ReadFromJsonAsync<RegisterDeviceResponse>();

            using var initReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pairing/initiate") { Content = JsonContent.Create(new InitiatePairingRequest()) };
            initReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win!.AccessToken);
            InitiatePairingResponse? s = await (await client.SendAsync(initReq)).Content.ReadFromJsonAsync<InitiatePairingResponse>();
            await client.PostAsJsonAsync("/api/v1/pairing/complete", new CompletePairingRequest(s!.PairingSessionId, s.PairingToken, null, "iPhone", new string('c', 64)));

            var payload = new NotificationProtocolV1Dto(
                "1", "msg-retry-001", "win:555",
                new NotificationSourceDto("Teams", "Teams"),
                new NotificationContentDto("Call", "Incoming"),
                new NotificationTimestampsDto(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(1)),
                new NotificationDeliveryDto("windows-live", win.DeviceId));

            // Attempt 1: APNs 503 -> 502 BadGateway, dedup reservation released
            using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/notifications") { Content = JsonContent.Create(payload) };
            req1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win.AccessToken);
            Assert.Equal(HttpStatusCode.BadGateway, (await client.SendAsync(req1)).StatusCode);

            // Attempt 2 (same messageId): APNs 200 -> 202 Accepted
            using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/notifications") { Content = JsonContent.Create(payload) };
            req2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win.AccessToken);
            Assert.Equal(HttpStatusCode.Accepted, (await client.SendAsync(req2)).StatusCode);
            Assert.Equal(2, downstreamAttempts);

            // Attempt 3 (same messageId after success): idempotently deduplicated -> 200 DuplicateIgnored without calling APNs again
            using var req3 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/notifications") { Content = JsonContent.Create(payload) };
            req3.Headers.Authorization = new AuthenticationHeaderValue("Bearer", win.AccessToken);
            HttpResponseMessage dup = await client.SendAsync(req3);
            Assert.Equal(HttpStatusCode.OK, dup.StatusCode);
            Assert.Equal(2, downstreamAttempts);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class FlakyDownstreamProvider(Func<DownstreamDeliveryOutcome> responder) : IDownstreamDeliveryProvider
    {
        public string ProviderName => "APNs";
        public bool IsConfigured => true;
        public Task<DownstreamDeliveryOutcome> DeliverAsync(RegisteredDeviceRecord targetIosDevice, NotificationProtocolV1Dto notification, CancellationToken cancellationToken) =>
            Task.FromResult(responder());
    }

    private sealed class CapturingLoggerProvider(List<string> sink) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(sink);
        public void Dispose() { }
    }

    private sealed class CapturingLogger(List<string> sink) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (sink)
            {
                sink.Add(formatter(state, exception));
            }
        }
    }
}
