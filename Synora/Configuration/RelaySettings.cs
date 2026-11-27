namespace Synora.Configuration;

/// <summary>
/// Non-secret persisted configuration for Synora Relay connectivity and paired iPhone metadata.
/// Authentication tokens are never stored here; they are protected via DPAPI in RelayCredentialStore.
/// </summary>
public sealed record RelaySettings(
    string RelayUrl,
    string? WindowsDeviceId,
    string WindowsDeviceName,
    bool HasStoredToken = false,
    string? PairedIosDeviceId = null,
    string? PairedIosDeviceName = null,
    DateTimeOffset? PairedAtUtc = null,
    bool AllowInsecureLoopbackHttp = true,
    bool IsRelayForwardingEnabled = false)
{
    public const string DefaultLocalRelayUrl = "http://127.0.0.1:5080";

    public static RelaySettings Default => new(
        RelayUrl: DefaultLocalRelayUrl,
        WindowsDeviceId: null,
        WindowsDeviceName: Environment.MachineName,
        HasStoredToken: false,
        PairedIosDeviceId: null,
        PairedIosDeviceName: null,
        PairedAtUtc: null,
        AllowInsecureLoopbackHttp: true,
        IsRelayForwardingEnabled: false);

    public bool IsRegistered => !string.IsNullOrWhiteSpace(WindowsDeviceId) && HasStoredToken;
    public bool IsPaired => IsRegistered && !string.IsNullOrWhiteSpace(PairedIosDeviceId);

    public static bool TryNormalizeRelayUrl(
        string? rawUrl,
        bool allowLoopbackHttp,
        out string normalizedUrl,
        out string? error)
    {
        normalizedUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(rawUrl) || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? uri))
        {
            error = "Enter a valid absolute Relay URL (for example, https://relay.example.com or http://127.0.0.1:5080).";
            return false;
        }

        bool isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        bool isLoopbackHttp = allowLoopbackHttp
            && string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && uri.IsLoopback;

        if (!isHttps && !isLoopbackHttp)
        {
            error = "Relay URL must use https:// (http:// is permitted only for loopback development).";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            error = "Relay URL must not include credentials, query parameters, or fragments.";
            return false;
        }

        normalizedUrl = uri.AbsoluteUri.TrimEnd('/');
        error = null;
        return true;
    }
}
