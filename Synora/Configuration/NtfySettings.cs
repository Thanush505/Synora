using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Synora.Configuration;

/// <summary>
/// Supported authentication modes for outbound ntfy HTTP delivery.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum NtfyAuthMode
{
    None = 0,
    BearerToken = 1
}

/// <summary>
/// Non-secret persisted configuration for outbound ntfy notification delivery.
/// Access tokens are never stored in this record or in ntfy-settings.json.
/// </summary>
public sealed partial record NtfySettings(
    bool IsForwardingEnabled,
    string ServerUrl,
    string Topic,
    NtfyAuthMode AuthMode = NtfyAuthMode.None,
    bool HasStoredToken = false)
{
    public const string DefaultServerUrl = "https://ntfy.sh";
    private const int MaxTopicLength = 128;
    private const int MaxTokenLength = 512;

    public static NtfySettings Default => new(
        IsForwardingEnabled: false,
        ServerUrl: DefaultServerUrl,
        Topic: string.Empty,
        AuthMode: NtfyAuthMode.None,
        HasStoredToken: false);

    /// <summary>
    /// Validates and normalizes non-secret ntfy settings without exposing topics or credentials in error messages.
    /// </summary>
    public static bool TryNormalizeAndValidate(
        bool isForwardingEnabled,
        string? rawServerUrl,
        string? rawTopic,
        bool requireTopic,
        out NtfySettings normalized,
        out string? validationError,
        NtfyAuthMode authMode = NtfyAuthMode.None,
        bool hasStoredToken = false)
    {
        NtfyAuthMode safeAuthMode = Enum.IsDefined(authMode) ? authMode : NtfyAuthMode.None;
        bool safeHasStoredToken = safeAuthMode == NtfyAuthMode.BearerToken && hasStoredToken;

        string trimmedUrl = string.IsNullOrWhiteSpace(rawServerUrl)
            ? DefaultServerUrl
            : rawServerUrl.Trim();

        if (!TryNormalizeServerUrl(trimmedUrl, out string normalizedUrl, out string? urlError))
        {
            normalized = new NtfySettings(false, trimmedUrl, rawTopic?.Trim() ?? string.Empty, safeAuthMode, safeHasStoredToken);
            validationError = urlError;
            return false;
        }

        string trimmedTopic = rawTopic?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedTopic))
        {
            if (requireTopic || isForwardingEnabled)
            {
                normalized = new NtfySettings(false, normalizedUrl, string.Empty, safeAuthMode, safeHasStoredToken);
                validationError = "Enter an ntfy topic name before enabling or testing delivery.";
                return false;
            }

            normalized = new NtfySettings(false, normalizedUrl, string.Empty, safeAuthMode, safeHasStoredToken);
            validationError = null;
            return true;
        }

        if (trimmedTopic.Length > MaxTopicLength || !TopicPattern().IsMatch(trimmedTopic))
        {
            normalized = new NtfySettings(false, normalizedUrl, trimmedTopic, safeAuthMode, safeHasStoredToken);
            validationError = "Topic must be 1–128 characters using only letters, numbers, '.', '_', or '-'.";
            return false;
        }

        normalized = new NtfySettings(isForwardingEnabled, normalizedUrl, trimmedTopic, safeAuthMode, safeHasStoredToken);
        validationError = null;
        return true;
    }

    public bool TryValidateForDelivery(out string? validationError) =>
        TryValidateForDelivery(HasStoredToken, out validationError);

    public bool TryValidateForDelivery(bool hasResolvedToken, out string? validationError)
    {
        if (!TryNormalizeAndValidate(
            IsForwardingEnabled,
            ServerUrl,
            Topic,
            requireTopic: true,
            out _,
            out validationError,
            AuthMode,
            hasResolvedToken))
        {
            return false;
        }

        if (AuthMode == NtfyAuthMode.BearerToken && !hasResolvedToken)
        {
            validationError = "Bearer Token authentication is enabled, but no access token is stored.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Validates a Bearer access token without echoing the token value in validation errors.
    /// </summary>
    public static bool TryValidateToken(string? rawToken, out string normalizedToken, out string? validationError)
    {
        normalizedToken = string.Empty;

        if (string.IsNullOrWhiteSpace(rawToken))
        {
            validationError = "Enter a Bearer access token.";
            return false;
        }

        string trimmed = rawToken.Trim();
        if (trimmed.Length > MaxTokenLength)
        {
            validationError = $"Access token must not exceed {MaxTokenLength} characters.";
            return false;
        }

        foreach (char c in trimmed)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                validationError = "Access token must not contain spaces or control characters.";
                return false;
            }
        }

        normalizedToken = trimmed;
        validationError = null;
        return true;
    }

    private static bool TryNormalizeServerUrl(string rawUrl, out string normalizedUrl, out string? error)
    {
        normalizedUrl = string.Empty;

        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out Uri? uri))
        {
            error = "Enter a valid absolute ntfy server URL (for example, https://ntfy.sh).";
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "ntfy server URL must use http:// or https://.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(uri.Host))
        {
            error = "ntfy server URL must include a valid host name.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            error = "ntfy server URL must not include query parameters or fragments.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            error = "Do not embed credentials inside the ntfy server URL.";
            return false;
        }

        normalizedUrl = uri.AbsoluteUri.TrimEnd('/');
        error = null;
        return true;
    }

    [GeneratedRegex("^[A-Za-z0-9._-]+$")]
    private static partial Regex TopicPattern();
}
