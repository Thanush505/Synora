using System.Text;
using System.Text.Json;
using Synora.Logging;
using Windows.Storage;

namespace Synora.Configuration;

/// <summary>
/// Persists non-secret Relay settings and paired-device metadata in LocalFolder\config\relay-settings.json.
/// </summary>
public sealed class RelaySettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly AppLogger _logger;
    private readonly string _settingsFilePath;

    public RelaySettingsStore(AppLogger logger, string? settingsFilePath = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _settingsFilePath = string.IsNullOrWhiteSpace(settingsFilePath)
            ? ResolveDefaultSettingsFilePath()
            : settingsFilePath;
    }

    public RelaySettings Load()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                _logger.Info("Config", "No persisted Relay settings found; using defaults.");
                return RelaySettings.Default;
            }

            string json = File.ReadAllText(_settingsFilePath, Encoding.UTF8);
            PersistedRelayDto? dto = JsonSerializer.Deserialize<PersistedRelayDto>(json, JsonOptions);
            if (dto is null)
            {
                return RelaySettings.Default;
            }

            bool allowLoopback = dto.AllowInsecureLoopbackHttp ?? true;
            string relayUrl = RelaySettings.TryNormalizeRelayUrl(dto.RelayUrl, allowLoopback, out string normalized, out _)
                ? normalized
                : RelaySettings.DefaultLocalRelayUrl;

            return new RelaySettings(
                RelayUrl: relayUrl,
                WindowsDeviceId: string.IsNullOrWhiteSpace(dto.WindowsDeviceId) ? null : dto.WindowsDeviceId.Trim(),
                WindowsDeviceName: string.IsNullOrWhiteSpace(dto.WindowsDeviceName) ? Environment.MachineName : dto.WindowsDeviceName.Trim(),
                HasStoredToken: dto.HasStoredToken ?? false,
                PairedIosDeviceId: string.IsNullOrWhiteSpace(dto.PairedIosDeviceId) ? null : dto.PairedIosDeviceId.Trim(),
                PairedIosDeviceName: string.IsNullOrWhiteSpace(dto.PairedIosDeviceName) ? null : dto.PairedIosDeviceName.Trim(),
                PairedAtUtc: dto.PairedAtUtc,
                AllowInsecureLoopbackHttp: allowLoopback,
                IsRelayForwardingEnabled: dto.IsRelayForwardingEnabled ?? false);
        }
        catch (Exception ex)
        {
            _logger.Error("Config", "Failed to load Relay settings; using defaults.", ex);
            return RelaySettings.Default;
        }
    }

    public bool Save(RelaySettings settings, out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(settings);

        try
        {
            string? dir = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var dto = new PersistedRelayDto
            {
                RelayUrl = settings.RelayUrl,
                WindowsDeviceId = settings.WindowsDeviceId,
                WindowsDeviceName = settings.WindowsDeviceName,
                HasStoredToken = settings.HasStoredToken,
                PairedIosDeviceId = settings.PairedIosDeviceId,
                PairedIosDeviceName = settings.PairedIosDeviceName,
                PairedAtUtc = settings.PairedAtUtc,
                AllowInsecureLoopbackHttp = settings.AllowInsecureLoopbackHttp,
                IsRelayForwardingEnabled = settings.IsRelayForwardingEnabled
            };

            string json = JsonSerializer.Serialize(dto, JsonOptions);
            File.WriteAllText(_settingsFilePath, json, Encoding.UTF8);
            _logger.Info("Config", $"Saved Relay settings (IsRegistered={settings.IsRegistered}, IsPaired={settings.IsPaired}).");
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Config", "Failed to save Relay settings.", ex);
            errorMessage = "Could not save Relay settings to local storage.";
            return false;
        }
    }

    private static string ResolveDefaultSettingsFilePath()
    {
        if (AppMetadata.HasPackageIdentity())
        {
            try
            {
                return Path.Combine(ApplicationData.Current.LocalFolder.Path, "config", "relay-settings.json");
            }
            catch
            {
                // Fall back to LocalApplicationData if LocalFolder is unavailable.
            }
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Synora", "config", "relay-settings.json");
    }

    private sealed class PersistedRelayDto
    {
        public string? RelayUrl { get; set; }
        public string? WindowsDeviceId { get; set; }
        public string? WindowsDeviceName { get; set; }
        public bool? HasStoredToken { get; set; }
        public string? PairedIosDeviceId { get; set; }
        public string? PairedIosDeviceName { get; set; }
        public DateTimeOffset? PairedAtUtc { get; set; }
        public bool? AllowInsecureLoopbackHttp { get; set; }
        public bool? IsRelayForwardingEnabled { get; set; }
    }
}
