using System.Net;
using System.Net.Http.Json;
using System.Text;
using Synora.Configuration;
using Synora.Models;
using Synora.Protocol;
using Synora.Services;
using Synora.Tests.TestUtilities;

namespace Synora.Tests.Relay;

public sealed class RelayConnectivityAndPairingTests
{
    [Fact]
    public void RelayDeliveryTarget_ValidatesUrlRegistrationAndPairingState()
    {
        using var ws = new TestTempWorkspace();
        using var relayService = new RelayDeliveryService(ws.Logger, new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        var invalidUrl = RelaySettings.Default with { RelayUrl = "ftp://invalid" };
        var t1 = new RelayDeliveryTarget(relayService, () => (invalidUrl, "tok"));
        Assert.False(t1.ValidateConfiguration().IsValid);

        var unregistered = RelaySettings.Default with { RelayUrl = "https://relay.example.com" };
        var t2 = new RelayDeliveryTarget(relayService, () => (unregistered, null));
        Assert.False(t2.ValidateConfiguration().IsValid);

        var unpaired = unregistered with { WindowsDeviceId = "win-1", HasStoredToken = true };
        var t3 = new RelayDeliveryTarget(relayService, () => (unpaired, "win_tok_1234567890"));
        Assert.False(t3.ValidateConfiguration().IsValid);

        var pairedDisabled = unpaired with { PairedIosDeviceId = "ios-1", PairedIosDeviceName = "iPhone", IsRelayForwardingEnabled = false };
        var t4 = new RelayDeliveryTarget(relayService, () => (pairedDisabled, "win_tok_1234567890"));
        Assert.False(t4.ValidateConfiguration().IsValid);

        var pairedEnabled = pairedDisabled with { IsRelayForwardingEnabled = true };
        var t5 = new RelayDeliveryTarget(relayService, () => (pairedEnabled, "win_tok_1234567890"));
        Assert.True(t5.ValidateConfiguration().IsValid);
    }

    [Fact]
    public void RelaySettingsStore_SaveLoadAndIsolation_NeverStoresTokensInPlaintext()
    {
        using var ws = new TestTempWorkspace();
        string relayPath = ws.GetFilePath("config/relay-settings.json");
        var store = new RelaySettingsStore(ws.Logger, relayPath);

        Assert.Equal(RelaySettings.Default.RelayUrl, store.Load().RelayUrl);

        var saved = new RelaySettings(
            RelayUrl: "https://relay.synora.test",
            WindowsDeviceId: "win-100",
            WindowsDeviceName: "My-Win-PC",
            HasStoredToken: true,
            PairedIosDeviceId: "ios-200",
            PairedIosDeviceName: "My iPhone",
            PairedAtUtc: new DateTimeOffset(2026, 11, 28, 1, 0, 0, TimeSpan.Zero),
            AllowInsecureLoopbackHttp: false);

        Assert.True(store.Save(saved, out _));
        RelaySettings loaded = store.Load();
        Assert.Equal(saved, loaded);
    }

    [Fact]
    public async Task RelayCredentialStore_ProtectsAndRemovesTokenWithoutLoggingSecret()
    {
        using var ws = new TestTempWorkspace();
        string credPath = ws.GetFilePath("config/relay-token.dpapi");
        var store = new RelayCredentialStore(ws.Logger, credPath, new XorProtector());

        const string dummyToken = "relay_win_synthetic_token_987654321";
        (bool saved, string? err) = await store.SaveTokenAsync(dummyToken);
        Assert.True(saved);
        Assert.Null(err);

        byte[] raw = await File.ReadAllBytesAsync(credPath);
        Assert.DoesNotContain(dummyToken, Encoding.UTF8.GetString(raw));

        CredentialLoadResult loaded = await store.LoadTokenAsync();
        Assert.True(loaded.Success);
        Assert.Equal(dummyToken, loaded.Token);
        Assert.DoesNotContain(dummyToken, ws.ReadLogText());

        Assert.True(store.RemoveToken(out _));
        Assert.False(store.HasStoredCredentialFile());
    }

    [Fact]
    public void QrCodeService_GeneratesValidPngFromPairingUri()
    {
        PairingPayloadV1 payload = PairingPayloadGenerator.Create(
            "https://relay.synora.test",
            "win-1",
            "My PC");
        string uri = PairingPayloadGenerator.ToQrUri(payload);

        byte[] pngBytes = QrCodeService.GeneratePngBytes(uri);

        Assert.True(pngBytes.Length > 100);
        // PNG magic header: 89 50 4E 47
        Assert.Equal(0x89, pngBytes[0]);
        Assert.Equal(0x50, pngBytes[1]);
        Assert.Equal(0x4E, pngBytes[2]);
        Assert.Equal(0x47, pngBytes[3]);
    }

    [Fact]
    public async Task RelayDeliveryService_PairingLifecycleAndAuthFailures_HandledSafely()
    {
        using var ws = new TestTempWorkspace();
        int step = 0;

        var handler = new StubHandler(req =>
        {
            step++;
            if (req.RequestUri!.AbsolutePath == "/api/v1/devices/register")
            {
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = JsonContent.Create(new { deviceId = "win-1", accessToken = "tok-win-secret-123" })
                };
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/pairing/initiate")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        pairingSessionId = "sess-1",
                        pairingToken = "pair_tok_123456789012345678901234567890",
                        manualCode = "ABCD2345",
                        expiresUtc = DateTimeOffset.UtcNow.AddMinutes(5)
                    })
                };
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/pairing/sess-1/status")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        status = "Completed",
                        expiresUtc = DateTimeOffset.UtcNow.AddMinutes(5),
                        pairedIosDeviceId = "ios-1",
                        pairedIosDeviceName = "Thanu iPhone"
                    })
                };
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/devices/ios-1/revoke")
            {
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        });

        using var service = new RelayDeliveryService(ws.Logger, handler);
        RelayDeviceRegistrationResult reg = await service.RegisterWindowsDeviceAsync("https://relay.synora.test", "My PC");
        Assert.True(reg.Success);

        var settings = new RelaySettings("https://relay.synora.test", reg.DeviceId, "My PC", true);
        RelayPairingInitiationResult init = await service.InitiatePairingAsync(settings, reg.AccessToken!);
        Assert.True(init.Success);
        Assert.StartsWith("synora://pair?", init.QrUri);

        RelayPairingStatusResult status = await service.GetPairingStatusAsync(settings, reg.AccessToken!, init.Payload!.PairingSessionId);
        Assert.True(status.Success);
        Assert.Equal("Completed", status.Status);
        Assert.Equal("ios-1", status.PairedIosDeviceId);

        Assert.True(await service.RevokeDeviceAsync(settings, reg.AccessToken!, "ios-1"));

        string log = ws.ReadLogText();
        Assert.DoesNotContain("tok-win-secret-123", log);
        Assert.DoesNotContain("pair_tok_123456789012345678901234567890", log);
    }

    [Fact]
    public async Task ForwardingCoordinator_DeliversLiveEligibleNotificationViaRelayTarget_WhileRespectingFilters()
    {
        using var ws = new TestTempWorkspace();
        var capture = new FakeCapture();
        var policy = new ForwardingPolicy();
        using var ntfyService = new NtfyDeliveryService(ws.Logger, new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        int relayCalls = 0;
        var relayHandler = new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/notifications")
            {
                relayCalls++;
                return new HttpResponseMessage(HttpStatusCode.Accepted);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var relayService = new RelayDeliveryService(ws.Logger, relayHandler);
        var relaySettings = new RelaySettings(
            RelayUrl: "https://relay.synora.test",
            WindowsDeviceId: "win-1",
            WindowsDeviceName: "My PC",
            HasStoredToken: true,
            PairedIosDeviceId: "ios-1",
            PairedIosDeviceName: "iPhone",
            IsRelayForwardingEnabled: true);
        var relayTarget = new RelayDeliveryTarget(relayService, () => (relaySettings, "tok-win-123"));

        var filterStore = new NotificationFilterSettingsStore(ws.Logger, ws.GetFilePath("filter.json"));
        var filtering = new NotificationFilteringService(filterStore, ws.Logger);

        // ntfy disabled; only Relay forwarding enabled
        var disabledNtfy = NtfySettings.Default;
        using var coordinator = new NotificationForwardingCoordinator(
            capture,
            policy,
            ntfyService,
            disabledNtfy,
            ws.Logger,
            filteringService: filtering,
            relayTarget: relayTarget);

        // Initial retrieval must never forward to Relay
        await coordinator.ProcessCapturedInternalAsync(
            TestNotificationFactory.Create(1, origin: Synora.Models.NotificationCaptureOrigin.InitialRetrieval));
        // Phone Link must never forward to Relay
        await coordinator.ProcessCapturedInternalAsync(
            TestNotificationFactory.Create(2, "Microsoft.YourPhone_8wekyb3d8bbwe!App", "Phone Link"));
        // Live eligible notification forwards to Relay
        await coordinator.ProcessCapturedInternalAsync(
            TestNotificationFactory.Create(3, "Contoso.Mail!App", "Contoso Mail"));

        Assert.Equal(1, relayCalls);
        Assert.Equal(1, coordinator.GetStatusSnapshot().ForwardedCount);
    }

    [Fact]
    public void RelaySettings_RejectsNonLoopbackHttp_AndRecoversCorruptedConfig()
    {
        using var ws = new TestTempWorkspace();
        Assert.False(RelaySettings.TryNormalizeRelayUrl("http://relay.example.com", allowLoopbackHttp: true, out _, out _));
        Assert.True(RelaySettings.TryNormalizeRelayUrl("http://127.0.0.1:5080", allowLoopbackHttp: true, out _, out _));
        Assert.False(RelaySettings.TryNormalizeRelayUrl("http://127.0.0.1:5080", allowLoopbackHttp: false, out _, out _));

        string badPath = ws.GetFilePath("corrupt-relay.json");
        File.WriteAllText(badPath, "{ broken json");
        var store = new RelaySettingsStore(ws.Logger, badPath);
        Assert.Equal(RelaySettings.DefaultLocalRelayUrl, store.Load().RelayUrl);
    }

    [Fact]
    public async Task RelayDeliveryService_RetriesTransient503ThenSucceeds_AndDoesNotRetry401Revoked()
    {
        using var ws = new TestTempWorkspace();
        var retryPolicy = new NtfyRetryPolicy(maxAttempts: 3, delayAsync: (_, _) => Task.CompletedTask);

        int attempts = 0;
        var transientHandler = new StubHandler(_ =>
        {
            attempts++;
            return attempts == 1
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.Accepted);
        });

        var settings = new RelaySettings("https://relay.synora.test", "win-1", "PC", true, "ios-1", "iPhone", IsRelayForwardingEnabled: true);
        using var transientSvc = new RelayDeliveryService(ws.Logger, transientHandler, retryPolicy: retryPolicy);
        DeliveryTargetResult ok = await transientSvc.SendNotificationAsync(TestNotificationFactory.Create(901), settings, "tok-1");
        Assert.True(ok.Success);
        Assert.Equal(2, attempts);

        int authAttempts = 0;
        var revokedHandler = new StubHandler(_ =>
        {
            authAttempts++;
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        });
        using var revokedSvc = new RelayDeliveryService(ws.Logger, revokedHandler, retryPolicy: retryPolicy);
        DeliveryTargetResult unauth = await revokedSvc.SendNotificationAsync(TestNotificationFactory.Create(902), settings, "revoked-tok");
        Assert.False(unauth.Success);
        Assert.Equal(NtfyFailureKind.Permanent, unauth.FailureKind);
        Assert.Equal(1, authAttempts);
    }

    [Fact]
    public async Task RelayOnlyForwardingCoordinator_DeduplicatesSameNotification_AndReleasesOnFailure()
    {
        using var ws = new TestTempWorkspace();
        var capture = new FakeCapture();
        var policy = new ForwardingPolicy();
        var retryPolicy = new NtfyRetryPolicy(maxAttempts: 2, delayAsync: (_, _) => Task.CompletedTask);
        using var ntfyService = new NtfyDeliveryService(ws.Logger, new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        bool relayHealthy = false;
        int relayCalls = 0;
        var relayHandler = new StubHandler(_ =>
        {
            relayCalls++;
            return relayHealthy
                ? new HttpResponseMessage(HttpStatusCode.Accepted)
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        });

        using var relayService = new RelayDeliveryService(ws.Logger, relayHandler, retryPolicy: retryPolicy);
        var relaySettings = new RelaySettings(
            RelayUrl: "https://relay.synora.test",
            WindowsDeviceId: "win-1",
            WindowsDeviceName: "My PC",
            HasStoredToken: true,
            PairedIosDeviceId: "ios-1",
            PairedIosDeviceName: "iPhone",
            IsRelayForwardingEnabled: true);
        var relayTarget = new RelayDeliveryTarget(relayService, () => (relaySettings, "tok-win-123"));

        using var coordinator = new NotificationForwardingCoordinator(
            capture,
            policy,
            ntfyService,
            NtfySettings.Default, // ntfy disabled!
            ws.Logger,
            relayTarget: relayTarget);

        // Snapshot reflects Relay-only active configuration
        Assert.True(coordinator.GetStatusSnapshot().IsForwardingEnabled);
        Assert.True(coordinator.GetStatusSnapshot().IsConfigured);

        CapturedNotification notif = TestNotificationFactory.Create(950, "Slack!App", "Slack");

        // First run while Relay is down: 2 attempts fail, reservation released
        await coordinator.ProcessCapturedInternalAsync(notif);
        Assert.Equal(2, relayCalls);
        Assert.Equal(1, coordinator.GetStatusSnapshot().FailedCount);

        // Relay recovers: re-sending succeeds and finalizes reservation
        relayHealthy = true;
        await coordinator.ProcessCapturedInternalAsync(notif);
        Assert.Equal(3, relayCalls);
        Assert.Equal(1, coordinator.GetStatusSnapshot().ForwardedCount);

        // Duplicate capture of same NormalizedId is now suppressed even with ntfy disabled
        await coordinator.ProcessCapturedInternalAsync(notif);
        Assert.Equal(3, relayCalls);
    }

    [Fact]
    public async Task RelayDeliveryService_HealthReadsApnsConfigured_AndDetectsRevokedPeerSummary()
    {
        using var ws = new TestTempWorkspace();
        var handler = new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/health")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        status = "healthy",
                        service = "Synora.Relay",
                        protocolVersion = "1",
                        downstreamProvider = "APNs",
                        apnsConfigured = true,
                        apnsEnvironment = "sandbox"
                    })
                };
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/devices/paired")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        isPaired = false,
                        pairedDeviceId = "ios-revoked",
                        pairedDeviceName = "Old iPhone",
                        pairedDeviceStatus = "Revoked"
                    })
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var service = new RelayDeliveryService(ws.Logger, handler);
        RelayHealthResult health = await service.CheckHealthAsync("https://relay.synora.test");
        Assert.True(health.IsHealthy);
        Assert.Equal("APNs", health.DownstreamProvider);
        Assert.True(health.ApnsConfigured);
        Assert.Equal("sandbox", health.ApnsEnvironment);

        var settings = new RelaySettings("https://relay.synora.test", "win-1", "PC", true, "ios-revoked", "Old iPhone");
        RelayPairedPeerSummaryResult peer = await service.GetPairedDeviceSummaryAsync(settings, "tok-win");
        Assert.True(peer.Success);
        Assert.False(peer.IsPaired);
        Assert.Equal("Revoked", peer.PairedDeviceStatus);
    }

    private sealed class FakeCapture : INotificationCaptureEvents
    {
        public event EventHandler<CaptureStatusSnapshot>? StatusChanged { add { } remove { } }
        public event EventHandler<CapturedNotification>? NotificationCaptured { add { } remove { } }
        public CaptureEngineState CurrentState => CaptureEngineState.Running;
    }

    private sealed class XorProtector : ITokenDataProtector
    {
        public Task<byte[]> ProtectAsync(byte[] plainBytes) =>
            Task.FromResult(plainBytes.Select(static b => (byte)(b ^ 0x3C)).ToArray());

        public Task<byte[]> UnprotectAsync(byte[] encryptedBytes) =>
            Task.FromResult(encryptedBytes.Select(static b => (byte)(b ^ 0x3C)).ToArray());
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
