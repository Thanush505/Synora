using System.Text;
using System.Text.Json;
using Synora.Logging;
using Windows.Storage;

namespace Synora.Configuration;

/// <summary>
/// Loads and saves non-secret update preferences in LocalFolder\config\update-settings.json.
/// Never touches ntfy settings, DPAPI credentials, filtering rules, or launch settings.
/// </summary>
public sealed class UpdateSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly AppLogger _logger;
    private readonly string _settingsFilePath;

    public UpdateSettingsStore(AppLogger logger, string? settingsFilePath = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _settingsFilePath = string.IsNullOrWhiteSpace(settingsFilePath)
            ? ResolveDefaultSettingsFilePath()
            : settingsFilePath;
    }

    public UpdateSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                _logger.Info("Updates", "No persisted update settings found; using recommended defaults.");
                return UpdateSettings.Default;
            }

            string json = File.ReadAllText(_settingsFilePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                return UpdateSettings.Default;
            }

            PersistedUpdateSettingsDto? dto = JsonSerializer.Deserialize<PersistedUpdateSettingsDto>(json, JsonOptions);
            if (dto is null)
            {
                return UpdateSettings.Default;
            }

            var settings = new UpdateSettings(
                AutoCheckForUpdates: dto.AutoCheckForUpdates ?? true,
                AutoDownloadUpdates: dto.AutoDownloadUpdates ?? true,
                AutoInstallUpdates: dto.AutoInstallUpdates ?? false,
                IncludePrereleases: dto.IncludePrereleases ?? false,
                LastCheckedUtc: dto.LastCheckedUtc,
                PostponedVersion: string.IsNullOrWhiteSpace(dto.PostponedVersion) ? null : dto.PostponedVersion.Trim());

            _logger.Info(
                "Updates",
                $"Loaded update settings (AutoCheck={settings.AutoCheckForUpdates}, AutoDownload={settings.AutoDownloadUpdates}, AutoInstall={settings.AutoInstallUpdates}, IncludePrereleases={settings.IncludePrereleases}).");
            return settings;
        }
        catch (Exception ex)
        {
            _logger.Error("Updates", "Failed to load update settings; using defaults.", ex);
            return UpdateSettings.Default;
        }
    }

    public bool Save(UpdateSettings settings, out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(settings);

        try
        {
            string? directory = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var dto = new PersistedUpdateSettingsDto
            {
                AutoCheckForUpdates = settings.AutoCheckForUpdates,
                AutoDownloadUpdates = settings.AutoDownloadUpdates,
                AutoInstallUpdates = settings.AutoInstallUpdates,
                IncludePrereleases = settings.IncludePrereleases,
                LastCheckedUtc = settings.LastCheckedUtc,
                PostponedVersion = settings.PostponedVersion
            };

            string json = JsonSerializer.Serialize(dto, JsonOptions);
            File.WriteAllText(_settingsFilePath, json, Encoding.UTF8);
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Updates", "Failed to save update settings.", ex);
            errorMessage = "Could not save update preferences to local application storage.";
            return false;
        }
    }

    private static string ResolveDefaultSettingsFilePath()
    {
        if (AppMetadata.HasPackageIdentity())
        {
            try
            {
                return Path.Combine(ApplicationData.Current.LocalFolder.Path, "config", "update-settings.json");
            }
            catch
            {
                // Fall back to LocalApplicationData if LocalFolder is unavailable.
            }
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Synora", "config", "update-settings.json");
    }

    private sealed class PersistedUpdateSettingsDto
    {
        public bool? AutoCheckForUpdates { get; set; }
        public bool? AutoDownloadUpdates { get; set; }
        public bool? AutoInstallUpdates { get; set; }
        public bool? IncludePrereleases { get; set; }
        public DateTimeOffset? LastCheckedUtc { get; set; }
        public string? PostponedVersion { get; set; }
    }
}
