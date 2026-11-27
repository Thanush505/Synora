using System.Text;
using System.Text.Json;
using Synora.Logging;
using Windows.Storage;

namespace Synora.Configuration;

/// <summary>
/// Loads and saves non-secret local ntfy delivery configuration without storing credentials or logging topic values.
/// </summary>
public sealed class NtfySettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly AppLogger _logger;
    private readonly string _settingsFilePath;

    public NtfySettingsStore(AppLogger logger, string? settingsFilePath = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _settingsFilePath = string.IsNullOrWhiteSpace(settingsFilePath)
            ? ResolveDefaultSettingsFilePath()
            : settingsFilePath;
    }

    public NtfySettings Load()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                _logger.Info("Config", "No persisted ntfy configuration found; using safe defaults (forwarding disabled).");
                return NtfySettings.Default;
            }

            string json = File.ReadAllText(_settingsFilePath, Encoding.UTF8);
            PersistedNtfySettingsDto? loaded = JsonSerializer.Deserialize<PersistedNtfySettingsDto>(json, JsonOptions);
            if (loaded is null)
            {
                _logger.Warning("Config", "Persisted ntfy configuration was empty; reverting to defaults.");
                return NtfySettings.Default;
            }

            NtfyAuthMode parsedMode = ParseAuthMode(loaded.AuthMode);

            if (NtfySettings.TryNormalizeAndValidate(
                loaded.IsForwardingEnabled,
                loaded.ServerUrl,
                loaded.Topic,
                requireTopic: false,
                out NtfySettings normalized,
                out string? error,
                parsedMode,
                loaded.HasStoredToken))
            {
                _logger.Info(
                    "Config",
                    $"Loaded ntfy configuration (ForwardingEnabled={normalized.IsForwardingEnabled}, HasTopic={!string.IsNullOrEmpty(normalized.Topic)}, AuthMode={normalized.AuthMode}).");
                return normalized;
            }

            _logger.Warning("Config", $"Persisted ntfy configuration failed validation ({error}); disabling forwarding.");
            return NtfySettings.Default;
        }
        catch (Exception ex)
        {
            _logger.Error("Config", "Failed to load ntfy configuration; using defaults.", ex);
            return NtfySettings.Default;
        }
    }

    public bool Save(NtfySettings settings, out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(settings);

        try
        {
            string? directory = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // Persist only non-secret fields; never write access tokens to ntfy-settings.json.
            var dto = new PersistedNtfySettingsDto
            {
                IsForwardingEnabled = settings.IsForwardingEnabled,
                ServerUrl = settings.ServerUrl,
                Topic = settings.Topic,
                AuthMode = settings.AuthMode.ToString(),
                HasStoredToken = settings.AuthMode == NtfyAuthMode.BearerToken && settings.HasStoredToken
            };

            string json = JsonSerializer.Serialize(dto, JsonOptions);
            File.WriteAllText(_settingsFilePath, json, Encoding.UTF8);

            _logger.Info(
                "Config",
                $"Saved ntfy configuration (ForwardingEnabled={dto.IsForwardingEnabled}, HasTopic={!string.IsNullOrEmpty(dto.Topic)}, AuthMode={dto.AuthMode}).");
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Config", "Failed to save ntfy configuration.", ex);
            errorMessage = "Could not save ntfy settings to local application storage.";
            return false;
        }
    }

    private static NtfyAuthMode ParseAuthMode(string? rawAuthMode)
    {
        if (string.IsNullOrWhiteSpace(rawAuthMode))
        {
            return NtfyAuthMode.None;
        }

        if (Enum.TryParse<NtfyAuthMode>(rawAuthMode.Trim(), ignoreCase: true, out NtfyAuthMode parsed)
            && Enum.IsDefined(parsed))
        {
            return parsed;
        }

        return NtfyAuthMode.None;
    }

    private static string ResolveDefaultSettingsFilePath()
    {
        if (AppMetadata.HasPackageIdentity())
        {
            try
            {
                return Path.Combine(ApplicationData.Current.LocalFolder.Path, "config", "ntfy-settings.json");
            }
            catch
            {
                // Fall back to LocalApplicationData if LocalFolder is unavailable.
            }
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Synora", "config", "ntfy-settings.json");
    }

    private sealed class PersistedNtfySettingsDto
    {
        public bool IsForwardingEnabled { get; set; }
        public string? ServerUrl { get; set; }
        public string? Topic { get; set; }
        public string? AuthMode { get; set; }
        public bool HasStoredToken { get; set; }
    }
}
