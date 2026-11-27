using Synora.Configuration;
using Synora.Services;
using Synora.Tests.TestUtilities;

namespace Synora.Tests.Filtering;

public sealed class NotificationFilteringServiceTests
{
    [Fact]
    public void AllApplicationsMode_IsDefaultAndPermitsEligibleApps()
    {
        using var ws = new TestTempWorkspace();
        var store = new NotificationFilterSettingsStore(ws.Logger, ws.GetFilePath("filter.json"));
        var service = new NotificationFilteringService(store, ws.Logger);

        Assert.Equal(NotificationFilteringMode.AllApplications, service.GetSnapshot().Mode);

        var notification = TestNotificationFactory.Create(1, "Contoso.Mail_123!App", "Contoso Mail");
        NotificationFilterDecision decision = service.Evaluate(notification);

        Assert.True(decision.ShouldForward);
        Assert.Equal(NotificationFilteringMode.AllApplications, decision.ActiveMode);
    }

    [Fact]
    public void EmptyAllowlist_RejectsAllEligibleApplications()
    {
        using var ws = new TestTempWorkspace();
        var store = new NotificationFilterSettingsStore(ws.Logger, ws.GetFilePath("filter.json"));
        var service = new NotificationFilteringService(store, ws.Logger);

        var app = TestNotificationFactory.Create(1, "Contoso.Mail_123!App", "Contoso Mail");
        service.ObserveApplication(app);
        Assert.True(service.SetMode(NotificationFilteringMode.Allowlist, out _));

        NotificationFilterDecision decision = service.Evaluate(app);
        Assert.False(decision.ShouldForward);
    }

    [Fact]
    public void AllowlistMode_PermitsOnlyExplicitlyAllowedApplications()
    {
        using var ws = new TestTempWorkspace();
        var store = new NotificationFilterSettingsStore(ws.Logger, ws.GetFilePath("filter.json"));
        var service = new NotificationFilteringService(store, ws.Logger);

        var allowedApp = TestNotificationFactory.Create(1, "Contoso.Mail_123!App", "Contoso Mail");
        var unlistedApp = TestNotificationFactory.Create(2, "Fabrikam.Chat_456!App", "Fabrikam Chat");
        service.ObserveApplication(allowedApp);
        service.ObserveApplication(unlistedApp);

        Assert.True(service.SetMode(NotificationFilteringMode.Allowlist, out _));
        Assert.True(service.SetApplicationRule("Contoso.Mail_123!App", ApplicationForwardingRule.Allow, out _));

        Assert.True(service.Evaluate(allowedApp).ShouldForward);
        Assert.False(service.Evaluate(unlistedApp).ShouldForward);
    }

    [Fact]
    public void EmptyBlocklist_PermitsEligibleApplications()
    {
        using var ws = new TestTempWorkspace();
        var store = new NotificationFilterSettingsStore(ws.Logger, ws.GetFilePath("filter.json"));
        var service = new NotificationFilteringService(store, ws.Logger);

        Assert.True(service.SetMode(NotificationFilteringMode.Blocklist, out _));

        var app = TestNotificationFactory.Create(1, "Contoso.Mail_123!App", "Contoso Mail");
        Assert.True(service.Evaluate(app).ShouldForward);
    }

    [Fact]
    public void BlocklistMode_RejectsBlockedApp_PermitsUnblockedApp_AndResetRestoresDefault()
    {
        using var ws = new TestTempWorkspace();
        var store = new NotificationFilterSettingsStore(ws.Logger, ws.GetFilePath("filter.json"));
        var service = new NotificationFilteringService(store, ws.Logger);

        var appA = TestNotificationFactory.Create(1, "Contoso.Mail_123!App", "Contoso Mail");
        var appB = TestNotificationFactory.Create(2, "Fabrikam.Chat_456!App", "Fabrikam Chat");
        service.ObserveApplication(appA);
        service.ObserveApplication(appB);

        Assert.True(service.SetMode(NotificationFilteringMode.Blocklist, out _));
        Assert.True(service.SetApplicationRule("Fabrikam.Chat_456!App", ApplicationForwardingRule.Block, out _));

        Assert.True(service.Evaluate(appA).ShouldForward);
        Assert.False(service.Evaluate(appB).ShouldForward);

        // Reset rule takes effect immediately at runtime without restarting.
        Assert.True(service.ResetApplicationRule("Fabrikam.Chat_456!App", out _));
        Assert.True(service.Evaluate(appB).ShouldForward);
    }

    [Fact]
    public void UnknownApplicationIdentity_RejectedInAllowlist_PermittedInBlocklist()
    {
        using var ws = new TestTempWorkspace();
        var store = new NotificationFilterSettingsStore(ws.Logger, ws.GetFilePath("filter.json"));
        var service = new NotificationFilteringService(store, ws.Logger);

        var unknown = TestNotificationFactory.Create(1, aumid: null, displayName: null);
        Assert.Null(NotificationFilteringService.ResolveAppKey(unknown));
        Assert.False(service.ObserveApplication(unknown));

        service.SetMode(NotificationFilteringMode.Allowlist, out _);
        Assert.False(service.Evaluate(unknown).ShouldForward);

        service.SetMode(NotificationFilteringMode.Blocklist, out _);
        Assert.True(service.Evaluate(unknown).ShouldForward);
    }

    [Fact]
    public void MissingAumid_UsesDisplayNameFallbackKeyAndSupportsRules()
    {
        using var ws = new TestTempWorkspace();
        var store = new NotificationFilterSettingsStore(ws.Logger, ws.GetFilePath("filter.json"));
        var service = new NotificationFilteringService(store, ws.Logger);

        var legacyApp = TestNotificationFactory.Create(1, aumid: "   ", displayName: "Legacy Win32 Tool");
        string? resolvedKey = NotificationFilteringService.ResolveAppKey(legacyApp);

        Assert.Equal("display:Legacy Win32 Tool", resolvedKey);
        Assert.True(service.ObserveApplication(legacyApp));

        KnownNotificationApplication discovered = Assert.Single(service.GetSnapshot().Applications);
        Assert.False(discovered.HasStableIdentifier);

        service.SetMode(NotificationFilteringMode.Allowlist, out _);
        Assert.False(service.Evaluate(legacyApp).ShouldForward);

        Assert.True(service.SetApplicationRule(resolvedKey!, ApplicationForwardingRule.Allow, out _));
        Assert.True(service.Evaluate(legacyApp).ShouldForward);
    }

    [Fact]
    public void ObserveApplication_DeduplicatesCaseInsensitively_AndUpdatesDisplayNamePreservingRule()
    {
        using var ws = new TestTempWorkspace();
        var store = new NotificationFilterSettingsStore(ws.Logger, ws.GetFilePath("filter.json"));
        var service = new NotificationFilteringService(store, ws.Logger);

        Assert.True(service.ObserveApplication(TestNotificationFactory.Create(1, "Contoso.Mail_123!App", "Contoso Mail")));
        Assert.True(service.SetApplicationRule("Contoso.Mail_123!App", ApplicationForwardingRule.Allow, out _));

        // Duplicate with different casing should not create a second entry.
        Assert.False(service.ObserveApplication(TestNotificationFactory.Create(2, "CONTOSO.MAIL_123!APP", "Contoso Mail")));
        Assert.Single(service.GetSnapshot().Applications);

        // Updated display name keeps stable identity and preserves existing Allow rule.
        Assert.True(service.ObserveApplication(TestNotificationFactory.Create(3, "Contoso.Mail_123!App", "Contoso Mail v2")));
        KnownNotificationApplication updated = Assert.Single(service.GetSnapshot().Applications);
        Assert.Equal("Contoso Mail v2", updated.DisplayName);
        Assert.Equal(ApplicationForwardingRule.Allow, updated.Rule);
    }

    [Theory]
    [InlineData(NotificationFilteringMode.AllApplications)]
    [InlineData(NotificationFilteringMode.Allowlist)]
    [InlineData(NotificationFilteringMode.Blocklist)]
    public void PhoneLinkNotifications_AreAlwaysExcludedAcrossAllModesAndNeverDiscovered(NotificationFilteringMode mode)
    {
        using var ws = new TestTempWorkspace();
        var store = new NotificationFilterSettingsStore(ws.Logger, ws.GetFilePath("filter.json"));
        var service = new NotificationFilteringService(store, ws.Logger);
        service.SetMode(mode, out _);

        var phoneLink = TestNotificationFactory.Create(
            1,
            aumid: "Microsoft.YourPhone_8wekyb3d8bbwe!App",
            displayName: "Phone Link");

        Assert.False(service.ObserveApplication(phoneLink));
        Assert.Empty(service.GetSnapshot().Applications);
        Assert.False(service.Evaluate(phoneLink).ShouldForward);
    }

    [Fact]
    public void ObserveApplication_NeverPersistsOrLogsNotificationTitleOrBody()
    {
        using var ws = new TestTempWorkspace();
        string cfgPath = ws.GetFilePath("filter.json");
        var store = new NotificationFilterSettingsStore(ws.Logger, cfgPath);
        var service = new NotificationFilteringService(store, ws.Logger);

        var secretNotif = TestNotificationFactory.Create(
            1,
            "Contoso.Mail_123!App",
            "Contoso Mail",
            title: "SensitiveSubject_998877",
            body: "ConfidentialVerificationCode_445566");

        service.ObserveApplication(secretNotif);

        string savedJson = File.ReadAllText(cfgPath);
        string logText = ws.ReadLogText();

        Assert.DoesNotContain("SensitiveSubject_998877", savedJson);
        Assert.DoesNotContain("ConfidentialVerificationCode_445566", savedJson);
        Assert.DoesNotContain("SensitiveSubject_998877", logText);
        Assert.DoesNotContain("ConfidentialVerificationCode_445566", logText);
    }
}
