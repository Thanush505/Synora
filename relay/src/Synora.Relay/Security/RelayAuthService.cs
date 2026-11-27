using System.Security.Cryptography;
using System.Text;
using Synora.Relay.Models;
using Synora.Relay.Storage;

namespace Synora.Relay.Security;

public sealed record AuthenticatedRelayDevice(
    RegisteredDeviceRecord Device);

public sealed class RelayAuthService
{
    public const string WindowsPublishScope = "windows:publish";
    public const string IosReadScope = "ios:read";

    private const string ManualAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    private readonly IRelayStore _store;

    public RelayAuthService(IRelayStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public static string GenerateCryptographicToken(int byteLength = 32)
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(byteLength);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static string GenerateManualCode(int length = 8)
    {
        Span<char> chars = stackalloc char[length];
        for (int i = 0; i < length; i++)
        {
            chars[i] = ManualAlphabet[RandomNumberGenerator.GetInt32(ManualAlphabet.Length)];
        }

        return new string(chars);
    }

    public static string HashSecret(string secret)
    {
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexStringLower(digest);
    }

    public static bool ConstantTimeEqualsHex(string a, string b)
    {
        byte[] ba = Encoding.UTF8.GetBytes(a);
        byte[] bb = Encoding.UTF8.GetBytes(b);
        return ba.Length == bb.Length && CryptographicOperations.FixedTimeEquals(ba, bb);
    }

    public AuthenticatedRelayDevice? AuthenticateBearerHeader(string? authorizationHeader)
    {
        if (string.IsNullOrWhiteSpace(authorizationHeader))
        {
            return null;
        }

        const string prefix = "Bearer ";
        if (!authorizationHeader.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string rawToken = authorizationHeader[prefix.Length..].Trim();
        if (rawToken.Length < 16)
        {
            return null;
        }

        string hash = HashSecret(rawToken);
        RegisteredDeviceRecord? device = _store.FindDeviceByTokenHash(hash);
        if (device is null || device.Status != RelayDeviceStatus.Active)
        {
            return null;
        }

        return new AuthenticatedRelayDevice(device);
    }

    public static string DefaultScopeFor(RelayDeviceType type) =>
        type == RelayDeviceType.Windows ? WindowsPublishScope : IosReadScope;
}
