using Synora.Configuration;
using Synora.Tests.TestUtilities;

namespace Synora.Tests.Persistence;

public sealed class SettingsPersistenceTests
{
    [Fact]
    public void LaunchBehaviorSettings_DefaultsAreAllFalse()
    {
        LaunchBehaviorSettings defaults = LaunchBehaviorSettings.Default;

        Assert.False(defaults.StartWithWindows);
        Assert.False(defaults.StartMinimizedToTray);
        Assert.False(defaults.AutoStartCapture);
    }

    [Fact]
    public void LaunchBehaviorSettingsStore_SaveAndLoadRoundTrip_AndMissingFileDefaults()
    {
        using var ws = new TestTempWorkspace();
        string path = ws.GetFilePath("config/launch-settings.json");
        var store = new LaunchBehaviorSettingsStore(ws.Logger, path);

        // Missing file -> defaults
        Assert.Equal(LaunchBehaviorSettings.Default, store.Load());

        var custom = new LaunchBehaviorSettings(
            StartWithWindows: true,
            StartMinimizedToTray: true,
            AutoStartCapture: true);

        Assert.True(store.Save(custom, out string? err));
        Assert.Null(err);
        Assert.Equal(custom, store.Load());
    }

    [Fact]
    public void LaunchBehaviorSettingsStore_MalformedAndPartialJson_HandledSafely()
    {
        using var ws = new TestTempWorkspace();
        string malformedPath = ws.GetFilePath("malformed-launch.json");
        File.WriteAllText(malformedPath, "{ broken json");
        var malformedStore = new LaunchBehaviorSettingsStore(ws.Logger, malformedPath);
        Assert.Equal(LaunchBehaviorSettings.Default, malformedStore.Load());

        string partialPath = ws.GetFilePath("partial-launch.json");
        File.WriteAllText(partialPath, "{\"AutoStartCapture\": true, \"FutureUnknownProperty\": \"ignored\"}");
        var partialStore = new LaunchBehaviorSettingsStore(ws.Logger, partialPath);
        LaunchBehaviorSettings loaded = partialStore.Load();

        Assert.False(loaded.StartWithWindows);
        Assert.False(loaded.StartMinimizedToTray);
        Assert.True(loaded.AutoStartCapture);
    }

    [Fact]
    public void NotificationFilterSettingsStore_Defaults_RoundTrip_AndMalformedRecovery()
    {
        using var ws = new TestTempWorkspace();
        string path = ws.GetFilePath("config/filter-settings.json");
        var store = new NotificationFilterSettingsStore(ws.Logger, path);

        NotificationFilterSettings missing = store.Load();
        Assert.Equal(NotificationFilteringMode.AllApplications, missing.Mode);
        Assert.Empty(missing.Applications);

        var saved = new NotificationFilterSettings(
            NotificationFilteringMode.Allowlist,
            [
                new KnownNotificationApplication(
                    "Contoso.Mail_123!App",
                    "Contoso.Mail_123!App",
                    "Contoso Mail",
                    ApplicationForwardingRule.Allow,
                    new DateTimeOffset(2026, 11, 25, 8, 0, 0, TimeSpan.Zero))
            ]);

        Assert.True(store.Save(saved, out string? error));
        Assert.Null(error);

        NotificationFilterSettings reloaded = store.Load();
        Assert.Equal(NotificationFilteringMode.Allowlist, reloaded.Mode);
        KnownNotificationApplication app = Assert.Single(reloaded.Applications);
        Assert.Equal("Contoso.Mail_123!App", app.AppKey);
        Assert.Equal(ApplicationForwardingRule.Allow, app.Rule);

        // Malformed recovery
        File.WriteAllText(path, "not-json-at-all");
        NotificationFilterSettings recovered = store.Load();
        Assert.Equal(NotificationFilteringMode.AllApplications, recovered.Mode);
        Assert.Empty(recovered.Applications);
    }

    [Fact]
    public void NotificationFilterSettingsStore_DeduplicatesAppsAndIgnoresUnknownProperties()
    {
        using var ws = new TestTempWorkspace();
        string path = ws.GetFilePath("dup-filter.json");

        const string json = """
        {
          "Mode": "Blocklist",
          "UnknownTopLevelField": true,
          "Applications": [
            {
              "AppKey": "Contoso.Mail_123!App",
              "AppUserModelId": "Contoso.Mail_123!App",
              "DisplayName": "Contoso Mail Old",
              "Rule": "Block",
              "FutureField": 42
            },
            {
              "AppKey": "CONTOSO.MAIL_123!APP",
              "AppUserModelId": "Contoso.Mail_123!App",
              "DisplayName": "Contoso Mail Updated",
              "Rule": "Default"
            }
          ]
        }
        """;
        File.WriteAllText(path, json);

        var store = new NotificationFilterSettingsStore(ws.Logger, path);
        NotificationFilterSettings loaded = store.Load();

        Assert.Equal(NotificationFilteringMode.Blocklist, loaded.Mode);
        KnownNotificationApplication merged = Assert.Single(loaded.Applications);
        Assert.Equal(ApplicationForwardingRule.Block, merged.Rule);
        Assert.Equal("Contoso Mail Updated", merged.DisplayName);
    }

    [Fact]
    public void SettingsStores_RemainCompletelyIsolatedInSharedConfigDirectory()
    {
        using var ws = new TestTempWorkspace();
        string ntfyPath = ws.GetFilePath("config/ntfy-settings.json");
        string launchPath = ws.GetFilePath("config/launch-settings.json");
        string filterPath = ws.GetFilePath("config/filter-settings.json");

        var ntfyStore = new NtfySettingsStore(ws.Logger, ntfyPath);
        var launchStore = new LaunchBehaviorSettingsStore(ws.Logger, launchPath);
        var filterStore = new NotificationFilterSettingsStore(ws.Logger, filterPath);

        var ntfy = new NtfySettings(true, "https://ntfy.example.test", "isolated-topic", NtfyAuthMode.BearerToken, true);
        var launch = new LaunchBehaviorSettings(true, true, false);
        var filter = new NotificationFilterSettings(
            NotificationFilteringMode.Blocklist,
            [new KnownNotificationApplication("App.One", "App.One", "App One", ApplicationForwardingRule.Block)]);

        Assert.True(ntfyStore.Save(ntfy, out _));
        Assert.True(launchStore.Save(launch, out _));
        Assert.True(filterStore.Save(filter, out _));

        // Mutating filter & launch settings never alters ntfy settings.
        Assert.True(filterStore.Save(NotificationFilterSettings.Default, out _));
        Assert.True(launchStore.Save(LaunchBehaviorSettings.Default, out _));

        Assert.Equal(ntfy, ntfyStore.Load());
    }
}
