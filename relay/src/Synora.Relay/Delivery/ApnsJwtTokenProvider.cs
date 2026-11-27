using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Synora.Relay.Delivery;

/// <summary>
/// Generates and caches ES256 JWT provider tokens for Apple Push Notification service (APNs)
/// using an Apple .p8 PKCS#8 ECDSA private key. Never logs private keys or JWTs.
/// </summary>
public sealed class ApnsJwtTokenProvider
{
    private static readonly TimeSpan TokenRefreshInterval = TimeSpan.FromMinutes(50);

    private readonly Lock _syncLock = new();
    private readonly Func<DateTimeOffset> _utcNow;

    private string? _cachedJwt;
    private DateTimeOffset _cachedAtUtc;

    public ApnsJwtTokenProvider(Func<DateTimeOffset>? utcNow = null)
    {
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public static bool ValidateOptions(ApnsOptions options, out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.TeamId) || options.TeamId.Trim().Length != 10)
        {
            errorMessage = "APNs TeamId must be a 10-character Apple Developer Team ID.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(options.KeyId) || options.KeyId.Trim().Length != 10)
        {
            errorMessage = "APNs KeyId must be a 10-character Key ID.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(options.BundleId))
        {
            errorMessage = "APNs BundleId is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(options.PrivateKeyPem)
            && (string.IsNullOrWhiteSpace(options.PrivateKeyPath) || !File.Exists(options.PrivateKeyPath)))
        {
            errorMessage = "APNs private key (.p8) is not configured or file does not exist.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    public void InvalidateCache()
    {
        lock (_syncLock)
        {
            _cachedJwt = null;
            _cachedAtUtc = default;
        }
    }

    public string GetOrCreateToken(ApnsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!ValidateOptions(options, out string? error))
        {
            throw new InvalidOperationException(error ?? "Invalid APNs configuration.");
        }

        DateTimeOffset now = _utcNow();

        lock (_syncLock)
        {
            if (_cachedJwt is not null && (now - _cachedAtUtc) < TokenRefreshInterval)
            {
                return _cachedJwt;
            }

            string pem = !string.IsNullOrWhiteSpace(options.PrivateKeyPem)
                ? options.PrivateKeyPem
                : File.ReadAllText(options.PrivateKeyPath, Encoding.UTF8);

            string jwt = CreateSignedJwt(options.TeamId.Trim(), options.KeyId.Trim(), pem, now);
            _cachedJwt = jwt;
            _cachedAtUtc = now;
            return jwt;
        }
    }

    public static string CreateSignedJwt(
        string teamId,
        string keyId,
        string pkcs8PrivateKeyPem,
        DateTimeOffset issuedAtUtc)
    {
        string headerJson = JsonSerializer.Serialize(new { alg = "ES256", kid = keyId });
        string payloadJson = JsonSerializer.Serialize(new { iss = teamId, iat = issuedAtUtc.ToUnixTimeSeconds() });

        string signingInput = $"{Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson))}.{Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson))}";

        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(pkcs8PrivateKeyPem);

        byte[] signature = ecdsa.SignData(
            Encoding.ASCII.GetBytes(signingInput),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        return $"{signingInput}.{Base64UrlEncode(signature)}";
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}
