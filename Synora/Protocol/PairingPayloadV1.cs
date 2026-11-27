using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Synora.Protocol;

/// <summary>
/// Ephemeral, single-use pairing payload shared from Windows Synora to iPhone (via QR URI or manual lookup).
/// Never contains permanent authentication credentials.
/// </summary>
public sealed record PairingPayloadV1(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("relayUrl")] string RelayUrl,
    [property: JsonPropertyName("pairingSessionId")] string PairingSessionId,
    [property: JsonPropertyName("pairingToken")] string PairingToken,
    [property: JsonPropertyName("expiresUtc")] DateTimeOffset ExpiresUtc,
    [property: JsonPropertyName("sourceDeviceId")] string SourceDeviceId,
    [property: JsonPropertyName("sourceDeviceName")] string SourceDeviceName,
    [property: JsonPropertyName("manualCode")] string? ManualCode = null)
{
    public bool IsExpired(DateTimeOffset utcNow) => utcNow >= ExpiresUtc;
}

public sealed record PairingPayloadValidationResult(
    bool IsValid,
    PairingPayloadV1? Payload,
    string? ErrorMessage);

/// <summary>
/// Generates, serializes, and validates short-lived cryptographic pairing payloads.
/// </summary>
public static class PairingPayloadGenerator
{
    public const string SupportedVersion = "1";
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(5);
    private const string ManualCodeAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    /// <summary>
    /// Creates a new cryptographic single-use pairing payload with a 256-bit random token
    /// and an optional 8-character lookup code (which must be rate-limited server-side).
    /// </summary>
    public static PairingPayloadV1 Create(
        string relayUrl,
        string sourceDeviceId,
        string sourceDeviceName,
        TimeSpan? ttl = null,
        DateTimeOffset? utcNow = null,
        bool includeManualCode = true,
        bool allowInsecureHttpForLocalDev = false)
    {
        if (!TryValidateRelayUrl(relayUrl, allowInsecureHttpForLocalDev, out string normalizedUrl, out string? urlError))
        {
            throw new ArgumentException(urlError, nameof(relayUrl));
        }

        if (string.IsNullOrWhiteSpace(sourceDeviceId))
        {
            throw new ArgumentException("Source device ID is required.", nameof(sourceDeviceId));
        }

        TimeSpan effectiveTtl = ttl ?? DefaultTtl;
        if (effectiveTtl <= TimeSpan.Zero || effectiveTtl > TimeSpan.FromMinutes(15))
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), "Pairing TTL must be between 1 second and 15 minutes.");
        }

        DateTimeOffset now = (utcNow ?? DateTimeOffset.UtcNow).ToUniversalTime();
        string sessionId = Guid.NewGuid().ToString("D");
        string token = GenerateCryptographicToken(32); // 256-bit single-use token
        string? manualCode = includeManualCode ? GenerateManualLookupCode(8) : null;
        string safeName = string.IsNullOrWhiteSpace(sourceDeviceName) ? "Windows PC" : sourceDeviceName.Trim();

        return new PairingPayloadV1(
            Version: SupportedVersion,
            RelayUrl: normalizedUrl,
            PairingSessionId: sessionId,
            PairingToken: token,
            ExpiresUtc: now.Add(effectiveTtl),
            SourceDeviceId: sourceDeviceId.Trim(),
            SourceDeviceName: safeName,
            ManualCode: manualCode);
    }

    public static string ToQrUri(PairingPayloadV1 payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        string baseUri =
            $"synora://pair?v={Uri.EscapeDataString(payload.Version)}" +
            $"&relay={Uri.EscapeDataString(payload.RelayUrl)}" +
            $"&pid={Uri.EscapeDataString(payload.PairingSessionId)}" +
            $"&tok={Uri.EscapeDataString(payload.PairingToken)}" +
            $"&exp={payload.ExpiresUtc.ToUnixTimeSeconds()}" +
            $"&did={Uri.EscapeDataString(payload.SourceDeviceId)}" +
            $"&dname={Uri.EscapeDataString(payload.SourceDeviceName)}";

        if (!string.IsNullOrWhiteSpace(payload.ManualCode))
        {
            baseUri += $"&code={Uri.EscapeDataString(payload.ManualCode)}";
        }

        return baseUri;
    }

    public static string ToJson(PairingPayloadV1 payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    public static PairingPayloadValidationResult ParseAndValidateJson(
        string? json,
        DateTimeOffset? utcNow = null,
        bool allowInsecureHttpForLocalDev = false)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new PairingPayloadValidationResult(false, null, "Pairing payload JSON was empty.");
        }

        try
        {
            PairingPayloadV1? parsed = JsonSerializer.Deserialize<PairingPayloadV1>(json, JsonOptions);
            return Validate(parsed, utcNow, allowInsecureHttpForLocalDev);
        }
        catch (JsonException)
        {
            return new PairingPayloadValidationResult(false, null, "Pairing payload contained malformed JSON.");
        }
    }

    public static PairingPayloadValidationResult Validate(
        PairingPayloadV1? payload,
        DateTimeOffset? utcNow = null,
        bool allowInsecureHttpForLocalDev = false)
    {
        if (payload is null)
        {
            return new PairingPayloadValidationResult(false, null, "Pairing payload was null.");
        }

        if (!string.Equals(payload.Version, SupportedVersion, StringComparison.Ordinal))
        {
            return new PairingPayloadValidationResult(false, null, $"Unsupported pairing version '{payload.Version}'.");
        }

        if (!TryValidateRelayUrl(payload.RelayUrl, allowInsecureHttpForLocalDev, out _, out string? urlError))
        {
            return new PairingPayloadValidationResult(false, null, urlError);
        }

        if (string.IsNullOrWhiteSpace(payload.PairingSessionId)
            || string.IsNullOrWhiteSpace(payload.PairingToken)
            || string.IsNullOrWhiteSpace(payload.SourceDeviceId))
        {
            return new PairingPayloadValidationResult(false, null, "Pairing payload is missing required fields.");
        }

        if (payload.PairingToken.Length < 32)
        {
            return new PairingPayloadValidationResult(false, null, "Pairing token does not meet minimum entropy length.");
        }

        DateTimeOffset now = (utcNow ?? DateTimeOffset.UtcNow).ToUniversalTime();
        if (payload.IsExpired(now))
        {
            return new PairingPayloadValidationResult(false, null, "Pairing payload has expired.");
        }

        return new PairingPayloadValidationResult(true, payload, null);
    }

    public static string GenerateCryptographicToken(int byteLength = 32)
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(byteLength);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static string GenerateManualLookupCode(int length = 8)
    {
        Span<char> chars = stackalloc char[length];
        for (int i = 0; i < length; i++)
        {
            chars[i] = ManualCodeAlphabet[RandomNumberGenerator.GetInt32(ManualCodeAlphabet.Length)];
        }

        return new string(chars);
    }

    private static bool TryValidateRelayUrl(
        string? rawUrl,
        bool allowInsecureHttpForLocalDev,
        out string normalizedUrl,
        out string? error)
    {
        normalizedUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(rawUrl) || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? uri))
        {
            error = "Relay URL must be a valid absolute URI.";
            return false;
        }

        bool isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        bool isLocalHttp = allowInsecureHttpForLocalDev
            && string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && uri.IsLoopback;

        if (!isHttps && !isLocalHttp)
        {
            error = "Relay URL must use https:// (http:// is permitted only for loopback development).";
            return false;
        }

        normalizedUrl = uri.AbsoluteUri.TrimEnd('/');
        error = null;
        return true;
    }
}
