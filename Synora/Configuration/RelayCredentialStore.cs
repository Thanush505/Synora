using System.Text;
using Synora.Logging;
using Windows.Storage;

namespace Synora.Configuration;

/// <summary>
/// Protects and persists the Windows Relay device Bearer token using Windows user-scoped DPAPI (LOCAL=user).
/// </summary>
public sealed class RelayCredentialStore
{
    private readonly AppLogger _logger;
    private readonly string _credentialFilePath;
    private readonly ITokenDataProtector _dataProtector;

    public RelayCredentialStore(AppLogger logger, string? credentialFilePath = null)
        : this(logger, credentialFilePath, new WindowsDpapiTokenProtector())
    {
    }

    internal RelayCredentialStore(
        AppLogger logger,
        string? credentialFilePath,
        ITokenDataProtector dataProtector)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _dataProtector = dataProtector ?? throw new ArgumentNullException(nameof(dataProtector));
        _credentialFilePath = string.IsNullOrWhiteSpace(credentialFilePath)
            ? ResolveDefaultCredentialFilePath()
            : credentialFilePath;
    }

    public bool HasStoredCredentialFile() => File.Exists(_credentialFilePath);

    public async Task<CredentialLoadResult> LoadTokenAsync()
    {
        try
        {
            if (!File.Exists(_credentialFilePath))
            {
                return new CredentialLoadResult(true, false, null, null);
            }

            byte[] encryptedBytes = await File.ReadAllBytesAsync(_credentialFilePath);
            if (encryptedBytes.Length == 0)
            {
                return new CredentialLoadResult(false, true, null, "Stored Relay token file is empty.");
            }

            byte[] plainBytes = await _dataProtector.UnprotectAsync(encryptedBytes);
            string token = Encoding.UTF8.GetString(plainBytes);
            Array.Clear(plainBytes, 0, plainBytes.Length);

            if (string.IsNullOrWhiteSpace(token))
            {
                return new CredentialLoadResult(false, true, null, "Stored Relay token is invalid.");
            }

            _logger.Info("Security", "Loaded DPAPI-protected Relay device token for current user.");
            return new CredentialLoadResult(true, true, token.Trim(), null);
        }
        catch (Exception ex)
        {
            _logger.Error("Security", "Failed to decrypt stored Relay device token.", ex);
            return new CredentialLoadResult(false, File.Exists(_credentialFilePath), null, "Stored Relay token could not be decrypted.");
        }
    }

    public async Task<(bool Success, string? ErrorMessage)> SaveTokenAsync(string rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return (false, "Relay token cannot be empty.");
        }

        byte[] plainBytes = Encoding.UTF8.GetBytes(rawToken.Trim());
        try
        {
            string? dir = Path.GetDirectoryName(_credentialFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            byte[] encryptedBytes = await _dataProtector.ProtectAsync(plainBytes);
            string tempPath = $"{_credentialFilePath}.tmp";
            await File.WriteAllBytesAsync(tempPath, encryptedBytes);
            File.Move(tempPath, _credentialFilePath, overwrite: true);

            _logger.Info("Security", "Saved DPAPI-protected Relay device token for current user.");
            return (true, null);
        }
        catch (Exception ex)
        {
            _logger.Error("Security", "Failed to protect and save Relay device token.", ex);
            return (false, "Could not save Relay device token using Windows DPAPI.");
        }
        finally
        {
            Array.Clear(plainBytes, 0, plainBytes.Length);
        }
    }

    public bool RemoveToken(out string? errorMessage)
    {
        try
        {
            if (File.Exists(_credentialFilePath))
            {
                File.Delete(_credentialFilePath);
                _logger.Info("Security", "Removed stored Relay device token.");
            }

            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Security", "Failed to remove stored Relay device token.", ex);
            errorMessage = "Could not remove stored Relay token.";
            return false;
        }
    }

    private static string ResolveDefaultCredentialFilePath()
    {
        if (AppMetadata.HasPackageIdentity())
        {
            try
            {
                return Path.Combine(ApplicationData.Current.LocalFolder.Path, "config", "relay-token.dpapi");
            }
            catch
            {
                // Fall back to LocalApplicationData if LocalFolder is unavailable.
            }
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Synora", "config", "relay-token.dpapi");
    }
}
