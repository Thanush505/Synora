using System.Net;
using Synora.Configuration;
using Synora.Models;
using Synora.Services;
using Synora.Tests.TestUtilities;

namespace Synora.Tests.Forwarding;

public sealed class ForwardingPolicyAndDeliveryTests
{
    private static NtfySettings CreateActiveSettings(
        NtfyAuthMode authMode = NtfyAuthMode.None,
        bool hasStoredToken = false) =>
        new(
            IsForwardingEnabled: true,
            ServerUrl: "https://ntfy.example.test",
            Topic: "synora-synthetic-topic",
            AuthMode: authMode,
            HasStoredToken: hasStoredToken);

    [Fact]
    public void InitialRetrievalNotifications_AreNeverForwarded()
    {
        var policy = new ForwardingPolicy();
        var initial = TestNotificationFactory.Create(1, origin: NotificationCaptureOrigin.InitialRetrieval);

        ForwardingDecision decision = policy.TryReserveForForwarding(initial, CreateActiveSettings());

        Assert.False(decision.ShouldForward);
        Assert.Equal(ForwardingDecisionKind.RejectInitialRetrieval, decision.Kind);
    }

    [Fact]
    public void LiveEligibleNotification_IsPermittedAndDeduplicatedUntilReleased()
    {
        var policy = new ForwardingPolicy();
        var live = TestNotificationFactory.Create(42, origin: NotificationCaptureOrigin.LiveEvent);

        ForwardingDecision first = policy.TryReserveForForwarding(live, CreateActiveSettings());
        ForwardingDecision duplicate = policy.TryReserveForForwarding(live, CreateActiveSettings());

        Assert.True(first.ShouldForward);
        Assert.Equal(ForwardingDecisionKind.Allow, first.Kind);
        Assert.False(duplicate.ShouldForward);
        Assert.Equal(ForwardingDecisionKind.RejectDuplicate, duplicate.Kind);

        // Releasing after transient delivery failure allows retry on subsequent reservation.
        policy.ReleaseOnFailure(live.NormalizedId);
        ForwardingDecision afterRelease = policy.TryReserveForForwarding(live, CreateActiveSettings());
        Assert.True(afterRelease.ShouldForward);
    }

    [Fact]
    public void ForwardingDisabled_OrIncompleteConfig_OrMissingBearerToken_IsRejected()
    {
        var policy = new ForwardingPolicy();
        var live = TestNotificationFactory.Create(1);

        var disabled = new NtfySettings(false, "https://ntfy.example.test", "topic");
        Assert.Equal(
            ForwardingDecisionKind.RejectDisabled,
            policy.TryReserveForForwarding(live, disabled).Kind);

        var missingTopic = new NtfySettings(true, "https://ntfy.example.test", string.Empty);
        Assert.Equal(
            ForwardingDecisionKind.RejectNotConfigured,
            policy.TryReserveForForwarding(live, missingTopic).Kind);

        var bearerMissingToken = CreateActiveSettings(NtfyAuthMode.BearerToken, hasStoredToken: false);
        Assert.Equal(
            ForwardingDecisionKind.RejectNotConfigured,
            policy.TryReserveForForwarding(live, bearerMissingToken, hasResolvedToken: false).Kind);
    }

    [Fact]
    public void PhoneLinkNotification_IsRejectedByForwardingPolicy()
    {
        var policy = new ForwardingPolicy();
        var phoneLink = TestNotificationFactory.Create(
            1,
            aumid: "Microsoft.YourPhone_8wekyb3d8bbwe!App",
            displayName: "Phone Link");

        ForwardingDecision decision = policy.TryReserveForForwarding(phoneLink, CreateActiveSettings());

        Assert.False(decision.ShouldForward);
        Assert.Equal(ForwardingDecisionKind.RejectExcludedSource, decision.Kind);
    }

    [Fact]
    public void FilteredNotification_RejectedBeforeDeduplicationReservation()
    {
        using var ws = new TestTempWorkspace();
        var store = new NotificationFilterSettingsStore(ws.Logger, ws.GetFilePath("filter.json"));
        var filtering = new NotificationFilteringService(store, ws.Logger);
        filtering.SetMode(NotificationFilteringMode.Allowlist, out _);

        var policy = new ForwardingPolicy();
        var live = TestNotificationFactory.Create(99, "Contoso.Mail_123!App", "Contoso Mail");
        filtering.ObserveApplication(live);

        ForwardingDecision rejected = policy.TryReserveForForwarding(live, CreateActiveSettings(), null, filtering);
        Assert.False(rejected.ShouldForward);
        Assert.Equal(ForwardingDecisionKind.RejectFiltered, rejected.Kind);

        // Allowing the app later lets the same NormalizedId proceed because it was never reserved while filtered.
        filtering.SetApplicationRule("Contoso.Mail_123!App", ApplicationForwardingRule.Allow, out _);
        ForwardingDecision allowed = policy.TryReserveForForwarding(live, CreateActiveSettings(), null, filtering);
        Assert.True(allowed.ShouldForward);
    }

    [Fact]
    public void ThrowingFilterEvaluator_FailsClosedAndRejectsForwardingSafely()
    {
        var policy = new ForwardingPolicy();
        var live = TestNotificationFactory.Create(77);
        INotificationFilterEvaluator brokenFilter = new ThrowingFilterEvaluator();

        ForwardingDecision decision = policy.TryReserveForForwarding(
            live,
            CreateActiveSettings(),
            hasResolvedToken: true,
            filterEvaluator: brokenFilter);

        Assert.False(decision.ShouldForward);
        Assert.Equal(ForwardingDecisionKind.RejectFiltered, decision.Kind);
    }

    [Fact]
    public async Task NtfyDeliveryService_WithMockHandler_SendsBearerHeaderAndNeverLogsSecrets()
    {
        using var ws = new TestTempWorkspace();
        HttpRequestMessage? capturedRequest = null;

        var handler = new DelegateHttpMessageHandler(req =>
        {
            capturedRequest = req;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var delivery = new NtfyDeliveryService(ws.Logger, handler);
        var settings = CreateActiveSettings(NtfyAuthMode.BearerToken, hasStoredToken: true);
        var notification = TestNotificationFactory.Create(
            12,
            title: "PrivateAlertTitle",
            body: "PrivateAlertBody");

        const string syntheticToken = "tk_synthetic_unit_test_secret_token";
        NtfyDeliveryResult result = await delivery.SendNotificationAsync(notification, settings, syntheticToken);

        Assert.True(result.Success);
        Assert.Equal(200, result.HttpStatusCode);
        Assert.NotNull(capturedRequest);
        Assert.Equal("Bearer", capturedRequest!.Headers.Authorization?.Scheme);
        Assert.Equal(syntheticToken, capturedRequest.Headers.Authorization?.Parameter);

        string logText = ws.ReadLogText();
        Assert.DoesNotContain(syntheticToken, logText);
        Assert.DoesNotContain("PrivateAlertTitle", logText);
        Assert.DoesNotContain("PrivateAlertBody", logText);
        Assert.DoesNotContain("synora-synthetic-topic", logText);
    }

    [Fact]
    public async Task NtfyDeliveryService_RedirectResponse_FailsWithoutFollowingRedirect()
    {
        using var ws = new TestTempWorkspace();
        var handler = new DelegateHttpMessageHandler(_ =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("https://untrusted.example.test/steal");
            return redirect;
        });

        using var delivery = new NtfyDeliveryService(ws.Logger, handler);
        var settings = CreateActiveSettings(NtfyAuthMode.BearerToken, hasStoredToken: true);

        NtfyDeliveryResult result = await delivery.SendNotificationAsync(
            TestNotificationFactory.Create(15),
            settings,
            "tk_synthetic_redirect_test");

        Assert.False(result.Success);
        Assert.Equal(302, result.HttpStatusCode);
    }

    private sealed class ThrowingFilterEvaluator : INotificationFilterEvaluator
    {
        public NotificationFilterDecision Evaluate(CapturedNotification? notification) =>
            throw new InvalidOperationException("Simulated filter failure");
    }

    private sealed class DelegateHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
