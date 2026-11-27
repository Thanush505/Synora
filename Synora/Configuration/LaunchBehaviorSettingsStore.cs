using System.Text;
using System.Text.Json;
using Synora.Logging;
using Windows.Storage;

namespace Synora.Configuration;

/// <summary>
/// Loads and saves non-secret launch behavior settings in local application storage.
/// Preserves existing ntfy settings and credentials in their dedicated stores.
/// </summary>
public sealed class LaunchBehaviorSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly AppLogger _logger;
    private readonly string _settingsFilePath;

    public LaunchBehaviorSettingsStore(AppLogger logger, string? settingsFilePath = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _settingsFilePath = string.IsNullOrWhiteSpace(settingsFilePath)
            ? ResolveDefaultSettingsFilePath()
            : settingsFilePath;
    }

    public LaunchBehaviorSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                _logger.Info("Config", "No persisted launch behavior settings found; using safe defaults.");
                return LaunchBehaviorSettings.Default;
            }

            string json = File.ReadAllText(_settingsFilePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                _logger.Warning("Config", "Persisted launch behavior settings file was empty; using safe defaults.");
                return LaunchBehaviorSettings.Default;
            }

            PersistedLaunchBehaviorDto? dto = JsonSerializer.Deserialize<PersistedLaunchBehaviorDto>(json, JsonOptions);
            if (dto is null)
            {
                _logger.Warning("Config", "Persisted launch behavior settings deserialized to null; using safe defaults.");
                return LaunchBehaviorSettings.Default;
            }

            var settings = new LaunchBehaviorSettings(
                StartWithWindows: dto.StartWithWindows ?? false,
                StartMinimizedToTray: dto.StartMinimizedToTray ?? false,
                AutoStartCapture: dto.AutoStartCapture ?? false);

            _logger.Info(
                "Config",
                $"Loaded launch behavior settings (StartWithWindows={settings.StartWithWindows}, StartMinimizedToTray={settings.StartMinimizedToTray}, AutoStartCapture={settings.AutoStartCapture}).");
            return settings;
        }
        catch (Exception ex)
        {
            _logger.Error("Config", "Failed to load launch behavior settings; using safe defaults.", ex);
            return LaunchBehaviorSettings.Default;
        }
    }

    public bool Save(LaunchBehaviorSettings settings, out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(settings);

        try
        {
            string? directory = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var dto = new PersistedLaunchBehaviorDto
            {
                StartWithWindows = settings.StartWithWindows,
                StartMinimizedToTray = settings.StartMinimizedToTray,
                AutoStartCapture = settings.AutoStartCapture
            };

            string json = JsonSerializer.Serialize(dto, JsonOptions);
            File.WriteAllText(_settingsFilePath, json, Encoding.UTF8);

            _logger.Info(
                "Config",
                $"Saved launch behavior settings (StartWithWindows={settings.StartWithWindows}, StartMinimizedToTray={settings.StartMinimizedToTray}, AutoStartCapture={settings.AutoStartCapture}).");
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Config", "Failed to save launch behavior settings.", ex);
            errorMessage = "Could not save launch behavior settings to local application storage.";
            return false;
        }
    }

    private static string ResolveDefaultSettingsFilePath()
    {
        if (AppMetadata.HasPackageIdentity())
        {
            try
            {
                return Path.Combine(ApplicationData.Current.LocalFolder.Path, "config", "launch-settings.json");
            }
            catch
            {
                // Fall back to LocalApplicationData if LocalFolder is unavailable.
            }
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Synora", "config", "launch-settings.json");
    }

    private sealed class PersistedLaunchBehaviorDto
    {
        public bool? StartWithWindows { get; set; }
        public bool? StartMinimizedToTray { get; set; }
        public bool? AutoStartCapture { get; set; }
    }
}
