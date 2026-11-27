using System.Text;
using System.Text.Json;
using Synora.Logging;
using Windows.Storage;

namespace Synora.Configuration;

/// <summary>
/// Persists non-secret notification filtering mode, per-application rules, and discovered app metadata
/// in LocalFolder\config\filter-settings.json without touching ntfy settings or DPAPI credentials.
/// </summary>
public sealed class NotificationFilterSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly AppLogger _logger;
    private readonly string _settingsFilePath;

    public NotificationFilterSettingsStore(AppLogger logger, string? settingsFilePath = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _settingsFilePath = string.IsNullOrWhiteSpace(settingsFilePath)
            ? ResolveDefaultSettingsFilePath()
            : settingsFilePath;
    }

    public NotificationFilterSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                _logger.Info("Config", "No persisted notification filter settings found; using defaults (AllApplications).");
                return NotificationFilterSettings.Default;
            }

            string json = File.ReadAllText(_settingsFilePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                _logger.Warning("Config", "Persisted notification filter settings file was empty; using defaults.");
                return NotificationFilterSettings.Default;
            }

            PersistedFilterSettingsDto? dto = JsonSerializer.Deserialize<PersistedFilterSettingsDto>(json, JsonOptions);
            if (dto is null)
            {
                _logger.Warning("Config", "Persisted notification filter settings deserialized to null; using defaults.");
                return NotificationFilterSettings.Default;
            }

            NotificationFilteringMode mode = ParseMode(dto.Mode);
            var deduped = new Dictionary<string, KnownNotificationApplication>(StringComparer.OrdinalIgnoreCase);

            if (dto.Applications is not null)
            {
                foreach (PersistedKnownAppDto? item in dto.Applications)
                {
                    if (item is null || string.IsNullOrWhiteSpace(item.AppKey))
                    {
                        continue;
                    }

                    string normalizedKey = item.AppKey.Trim();
                    string? normalizedAumid = string.IsNullOrWhiteSpace(item.AppUserModelId)
                        ? null
                        : item.AppUserModelId.Trim();
                    string displayName = string.IsNullOrWhiteSpace(item.DisplayName)
                        ? (normalizedAumid ?? normalizedKey)
                        : item.DisplayName.Trim();
                    ApplicationForwardingRule rule = ParseRule(item.Rule);

                    var app = new KnownNotificationApplication(
                        AppKey: normalizedKey,
                        AppUserModelId: normalizedAumid,
                        DisplayName: displayName,
                        Rule: rule,
                        LastSeenUtc: item.LastSeenUtc);

                    if (!deduped.TryGetValue(normalizedKey, out KnownNotificationApplication? existing))
                    {
                        deduped[normalizedKey] = app;
                    }
                    else
                    {
                        // Merge duplicate records safely: prefer explicit non-default rule and newer metadata.
                        ApplicationForwardingRule mergedRule = existing.Rule != ApplicationForwardingRule.Default
                            ? existing.Rule
                            : app.Rule;
                        string mergedDisplay = !string.IsNullOrWhiteSpace(app.DisplayName) ? app.DisplayName : existing.DisplayName;
                        string? mergedAumid = existing.AppUserModelId ?? app.AppUserModelId;
                        DateTimeOffset? mergedLastSeen =
                            existing.LastSeenUtc >= app.LastSeenUtc ? existing.LastSeenUtc : app.LastSeenUtc;

                        deduped[normalizedKey] = new KnownNotificationApplication(
                            normalizedKey,
                            mergedAumid,
                            mergedDisplay,
                            mergedRule,
                            mergedLastSeen);
                    }
                }
            }

            List<KnownNotificationApplication> apps = deduped.Values
                .OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.AppKey, StringComparer.OrdinalIgnoreCase)
                .ToList();

            _logger.Info("Config", $"Loaded notification filter settings (Mode={mode}, KnownApps={apps.Count}).");
            return new NotificationFilterSettings(mode, apps);
        }
        catch (Exception ex)
        {
            _logger.Error("Config", "Failed to load notification filter settings; using defaults.", ex);
            return NotificationFilterSettings.Default;
        }
    }

    public bool Save(NotificationFilterSettings settings, out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(settings);

        try
        {
            string? directory = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var dto = new PersistedFilterSettingsDto
            {
                Mode = settings.Mode.ToString(),
                Applications = settings.Applications
                    .Select(a => new PersistedKnownAppDto
                    {
                        AppKey = a.AppKey,
                        AppUserModelId = a.AppUserModelId,
                        DisplayName = a.DisplayName,
                        Rule = a.Rule.ToString(),
                        LastSeenUtc = a.LastSeenUtc
                    })
                    .ToList()
            };

            string json = JsonSerializer.Serialize(dto, JsonOptions);
            File.WriteAllText(_settingsFilePath, json, Encoding.UTF8);

            _logger.Info("Config", $"Saved notification filter settings (Mode={settings.Mode}, KnownApps={dto.Applications.Count}).");
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Config", "Failed to save notification filter settings.", ex);
            errorMessage = "Could not save notification filtering settings to local application storage.";
            return false;
        }
    }

    private static NotificationFilteringMode ParseMode(string? raw)
    {
        if (!string.IsNullOrWhiteSpace(raw)
            && Enum.TryParse<NotificationFilteringMode>(raw.Trim(), ignoreCase: true, out NotificationFilteringMode parsed)
            && Enum.IsDefined(parsed))
        {
            return parsed;
        }

        return NotificationFilteringMode.AllApplications;
    }

    private static ApplicationForwardingRule ParseRule(string? raw)
    {
        if (!string.IsNullOrWhiteSpace(raw)
            && Enum.TryParse<ApplicationForwardingRule>(raw.Trim(), ignoreCase: true, out ApplicationForwardingRule parsed)
            && Enum.IsDefined(parsed))
        {
            return parsed;
        }

        return ApplicationForwardingRule.Default;
    }

    private static string ResolveDefaultSettingsFilePath()
    {
        if (AppMetadata.HasPackageIdentity())
        {
            try
            {
                return Path.Combine(ApplicationData.Current.LocalFolder.Path, "config", "filter-settings.json");
            }
            catch
            {
                // Fall back to LocalApplicationData if LocalFolder is unavailable.
            }
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Synora", "config", "filter-settings.json");
    }

    private sealed class PersistedFilterSettingsDto
    {
        public string? Mode { get; set; }
        public List<PersistedKnownAppDto>? Applications { get; set; }
    }

    private sealed class PersistedKnownAppDto
    {
        public string? AppKey { get; set; }
        public string? AppUserModelId { get; set; }
        public string? DisplayName { get; set; }
        public string? Rule { get; set; }
        public DateTimeOffset? LastSeenUtc { get; set; }
    }
}
