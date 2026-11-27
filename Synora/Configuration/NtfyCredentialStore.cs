using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Synora.Logging;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Synora.Configuration;

/// <summary>
/// Result of attempting to load a DPAPI-protected ntfy Bearer token from local storage.
/// </summary>
public sealed record CredentialLoadResult(
    bool Success,
    bool Exists,
    string? Token,
    string? ErrorMessage);

/// <summary>
/// Abstraction over user-scoped binary secret protection to allow deterministic unit testing
/// without modifying production Windows DPAPI behavior.
/// </summary>
internal interface ITokenDataProtector
{
    Task<byte[]> ProtectAsync(byte[] plainBytes);
    Task<byte[]> UnprotectAsync(byte[] encryptedBytes);
}

internal sealed class WindowsDpapiTokenProtector : ITokenDataProtector
{
    private const string ProtectionDescriptor = "LOCAL=user";

    public async Task<byte[]> ProtectAsync(byte[] plainBytes)
    {
        var provider = new DataProtectionProvider(ProtectionDescriptor);
        IBuffer protectedBuffer = await provider.ProtectAsync(plainBytes.AsBuffer());
        return protectedBuffer.ToArray();
    }

    public async Task<byte[]> UnprotectAsync(byte[] encryptedBytes)
    {
        var provider = new DataProtectionProvider();
        IBuffer unprotectedBuffer = await provider.UnprotectAsync(encryptedBytes.AsBuffer());
        return unprotectedBuffer.ToArray();
    }
}

/// <summary>
/// Protects and persists the optional ntfy Bearer access token using Windows user-scoped DPAPI (LOCAL=user).
/// </summary>
public sealed class NtfyCredentialStore
{
    private readonly AppLogger _logger;
    private readonly string _credentialFilePath;
    private readonly ITokenDataProtector _dataProtector;

    public NtfyCredentialStore(AppLogger logger, string? credentialFilePath = null)
        : this(logger, credentialFilePath, new WindowsDpapiTokenProtector())
    {
    }

    internal NtfyCredentialStore(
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
                return new CredentialLoadResult(Success: true, Exists: false, Token: null, ErrorMessage: null);
            }

            byte[] encryptedBytes = await File.ReadAllBytesAsync(_credentialFilePath);
            if (encryptedBytes.Length == 0)
            {
                _logger.Warning("Security", "Stored ntfy credential file was empty.");
                return new CredentialLoadResult(
                    Success: false,
                    Exists: true,
                    Token: null,
                    ErrorMessage: "Stored ntfy access token file is empty or corrupted. Re-enter or remove the saved token.");
            }

            byte[] plainBytes = await _dataProtector.UnprotectAsync(encryptedBytes);
            string rawToken = Encoding.UTF8.GetString(plainBytes);
            Array.Clear(plainBytes, 0, plainBytes.Length);

            if (!NtfySettings.TryValidateToken(rawToken, out string validatedToken, out _))
            {
                _logger.Warning("Security", "Decrypted ntfy access token failed format validation.");
                return new CredentialLoadResult(
                    Success: false,
                    Exists: true,
                    Token: null,
                    ErrorMessage: "Stored ntfy access token is invalid. Re-enter or remove the saved token.");
            }

            _logger.Info("Security", "Loaded DPAPI-protected ntfy access token for current user.");
            return new CredentialLoadResult(Success: true, Exists: true, Token: validatedToken, ErrorMessage: null);
        }
        catch (Exception ex)
        {
            _logger.Error("Security", "Failed to decrypt or read stored ntfy access token.", ex);
            return new CredentialLoadResult(
                Success: false,
                Exists: File.Exists(_credentialFilePath),
                Token: null,
                ErrorMessage: "Stored ntfy access token could not be decrypted for this Windows user. Re-enter or remove the saved token.");
        }
    }

    public async Task<(bool Success, string? ErrorMessage)> SaveTokenAsync(string rawToken)
    {
        if (!NtfySettings.TryValidateToken(rawToken, out string normalizedToken, out string? validationError))
        {
            return (false, validationError);
        }

        byte[] plainBytes = Encoding.UTF8.GetBytes(normalizedToken);
        try
        {
            string? directory = Path.GetDirectoryName(_credentialFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            byte[] encryptedBytes = await _dataProtector.ProtectAsync(plainBytes);

            string tempPath = $"{_credentialFilePath}.tmp";
            await File.WriteAllBytesAsync(tempPath, encryptedBytes);
            File.Move(tempPath, _credentialFilePath, overwrite: true);

            _logger.Info("Security", "Saved DPAPI-protected ntfy access token for current Windows user.");
            return (true, null);
        }
        catch (Exception ex)
        {
            _logger.Error("Security", "Failed to protect and save ntfy access token.", ex);
            return (false, "Could not securely store the ntfy access token using Windows DPAPI.");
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
                _logger.Info("Security", "Removed stored ntfy access token.");
            }

            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Security", "Failed to remove stored ntfy access token.", ex);
            errorMessage = "Could not remove the stored ntfy access token file.";
            return false;
        }
    }

    private static string ResolveDefaultCredentialFilePath()
    {
        if (AppMetadata.HasPackageIdentity())
        {
            try
            {
                return Path.Combine(ApplicationData.Current.LocalFolder.Path, "config", "ntfy-token.dpapi");
            }
            catch
            {
                // Fall back to LocalApplicationData if LocalFolder is unavailable.
            }
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "Synora", "config", "ntfy-token.dpapi");
    }
}
