using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Synora.Configuration;
using Synora.Logging;
using Synora.Models;
using Synora.Protocol;

namespace Synora.Services;

public sealed record RelayHealthResult(
    bool IsHealthy,
    string StatusText,
    string? DownstreamProvider = null,
    bool ApnsConfigured = false,
    string? ApnsEnvironment = null);

public sealed record RelayPairedPeerSummaryResult(
    bool Success,
    bool IsPaired,
    string? PairedDeviceId,
    string? PairedDeviceName,
    string? PairedDeviceStatus,
    string? ErrorMessage);

public sealed record RelayDeviceRegistrationResult(
    bool Success,
    string? DeviceId,
    string? AccessToken,
    string? ErrorMessage);

public sealed record RelayPairingInitiationResult(
    bool Success,
    PairingPayloadV1? Payload,
    string? QrUri,
    string? ErrorMessage);

public sealed record RelayPairingStatusResult(
    bool Success,
    string Status,
    DateTimeOffset? ExpiresUtc,
    string? PairedIosDeviceId,
    string? PairedIosDeviceName,
    string? ErrorMessage);

public sealed record RelayTokenRotationResult(
    bool Success,
    string? AccessToken,
    string? ErrorMessage);

/// <summary>
/// Communicates with Synora.Relay over HTTP/HTTPS for health checks, device registration,
/// pairing initiation/polling/cancellation, token rotation, revocation, and Protocol v1 delivery.
/// Never logs Bearer tokens, pairing tokens, or notification content.
/// </summary>
public sealed class RelayDeliveryService : IDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly AppLogger _logger;
    private readonly HttpClient _httpClient;
    private readonly NtfyRetryPolicy _retryPolicy;
    private bool _isDisposed;

    public RelayDeliveryService(
        AppLogger logger,
        HttpMessageHandler? httpMessageHandler = null,
        TimeSpan? timeout = null,
        NtfyRetryPolicy? retryPolicy = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _retryPolicy = retryPolicy ?? NtfyRetryPolicy.Default;

        HttpMessageHandler handler = httpMessageHandler ?? new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            AllowAutoRedirect = false
        };

        _httpClient = new HttpClient(handler, disposeHandler: httpMessageHandler is null)
        {
            Timeout = timeout ?? DefaultTimeout
        };
        _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Synora", AppMetadata.ReleaseVersion));
    }

    public async Task<RelayHealthResult> CheckHealthAsync(
        string relayUrl,
        bool allowLoopbackHttp = true,
        CancellationToken cancellationToken = default)
    {
        if (!RelaySettings.TryNormalizeRelayUrl(relayUrl, allowLoopbackHttp, out string baseUrl, out string? error))
        {
            return new RelayHealthResult(false, error ?? "Invalid Relay URL.");
        }

        try
        {
            using HttpResponseMessage resp = await _httpClient.GetAsync($"{baseUrl}/health", cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                return new RelayHealthResult(false, $"Relay returned HTTP {(int)resp.StatusCode}.");
            }

            using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cancellationToken));
            string? provider = doc.RootElement.TryGetProperty("downstreamProvider", out JsonElement p)
                ? p.GetString()
                : null;
            bool apnsConfigured = doc.RootElement.TryGetProperty("apnsConfigured", out JsonElement ac)
                && ac.ValueKind is JsonValueKind.True or JsonValueKind.False
                && ac.GetBoolean();
            string? apnsEnv = doc.RootElement.TryGetProperty("apnsEnvironment", out JsonElement ae)
                ? ae.GetString()
                : null;
            return new RelayHealthResult(true, "Connected", provider, apnsConfigured, apnsEnv);
        }
        catch (Exception ex)
        {
            _logger.Warning("Relay", $"Relay health check failed: {ex.GetType().Name}.");
            return new RelayHealthResult(false, "Could not reach Relay server.");
        }
    }

    public async Task<RelayPairedPeerSummaryResult> GetPairedDeviceSummaryAsync(
        RelaySettings settings,
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        if (!RelaySettings.TryNormalizeRelayUrl(settings.RelayUrl, settings.AllowInsecureLoopbackHttp, out string baseUrl, out string? error))
        {
            return new RelayPairedPeerSummaryResult(false, false, null, null, null, error);
        }

        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return new RelayPairedPeerSummaryResult(false, false, null, null, null, "Missing Relay device token.");
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/devices/paired");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using HttpResponseMessage resp = await _httpClient.SendAsync(req, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                return new RelayPairedPeerSummaryResult(false, false, null, null, null, $"Paired peer check failed (HTTP {(int)resp.StatusCode}).");
            }

            PairedPeerSummaryDto? dto = await resp.Content.ReadFromJsonAsync<PairedPeerSummaryDto>(cancellationToken: cancellationToken);
            if (dto is null)
            {
                return new RelayPairedPeerSummaryResult(false, false, null, null, null, "Empty paired peer response.");
            }

            return new RelayPairedPeerSummaryResult(true, dto.IsPaired, dto.PairedDeviceId, dto.PairedDeviceName, dto.PairedDeviceStatus, null);
        }
        catch (Exception ex)
        {
            _logger.Warning("Relay", $"Paired peer check error: {ex.GetType().Name}.");
            return new RelayPairedPeerSummaryResult(false, false, null, null, null, "Could not check paired peer status.");
        }
    }

    public async Task<RelayDeviceRegistrationResult> RegisterWindowsDeviceAsync(
        string relayUrl,
        string deviceName,
        bool allowLoopbackHttp = true,
        CancellationToken cancellationToken = default)
    {
        if (!RelaySettings.TryNormalizeRelayUrl(relayUrl, allowLoopbackHttp, out string baseUrl, out string? error))
        {
            return new RelayDeviceRegistrationResult(false, null, null, error);
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/devices/register")
            {
                Content = JsonContent.Create(new
                {
                    deviceName = string.IsNullOrWhiteSpace(deviceName) ? Environment.MachineName : deviceName.Trim(),
                    deviceType = "Windows"
                })
            };

            using HttpResponseMessage resp = await _httpClient.SendAsync(req, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                return new RelayDeviceRegistrationResult(false, null, null, $"Relay registration failed (HTTP {(int)resp.StatusCode}).");
            }

            RegisterResponseDto? dto = await resp.Content.ReadFromJsonAsync<RegisterResponseDto>(cancellationToken: cancellationToken);
            if (dto is null || string.IsNullOrWhiteSpace(dto.DeviceId) || string.IsNullOrWhiteSpace(dto.AccessToken))
            {
                return new RelayDeviceRegistrationResult(false, null, null, "Relay returned an incomplete registration response.");
            }

            _logger.Info("Relay", $"Registered Windows device with Relay (DeviceId={dto.DeviceId}).");
            return new RelayDeviceRegistrationResult(true, dto.DeviceId, dto.AccessToken, null);
        }
        catch (Exception ex)
        {
            _logger.Warning("Relay", $"Relay registration error: {ex.GetType().Name}.");
            return new RelayDeviceRegistrationResult(false, null, null, "Could not reach Relay server for registration.");
        }
    }

    public async Task<RelayPairingInitiationResult> InitiatePairingAsync(
        RelaySettings settings,
        string accessToken,
        int ttlSeconds = 300,
        CancellationToken cancellationToken = default)
    {
        if (!RelaySettings.TryNormalizeRelayUrl(settings.RelayUrl, settings.AllowInsecureLoopbackHttp, out string baseUrl, out string? error))
        {
            return new RelayPairingInitiationResult(false, null, null, error);
        }

        if (string.IsNullOrWhiteSpace(settings.WindowsDeviceId) || string.IsNullOrWhiteSpace(accessToken))
        {
            return new RelayPairingInitiationResult(false, null, null, "Windows device must be registered before initiating pairing.");
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/pairing/initiate")
            {
                Content = JsonContent.Create(new { ttlSeconds })
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            using HttpResponseMessage resp = await _httpClient.SendAsync(req, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                return new RelayPairingInitiationResult(false, null, null, $"Failed to initiate pairing (HTTP {(int)resp.StatusCode}).");
            }

            InitiatePairingDto? dto = await resp.Content.ReadFromJsonAsync<InitiatePairingDto>(cancellationToken: cancellationToken);
            if (dto is null || string.IsNullOrWhiteSpace(dto.PairingSessionId) || string.IsNullOrWhiteSpace(dto.PairingToken))
            {
                return new RelayPairingInitiationResult(false, null, null, "Relay returned an invalid pairing session.");
            }

            var payload = new PairingPayloadV1(
                Version: PairingPayloadGenerator.SupportedVersion,
                RelayUrl: baseUrl,
                PairingSessionId: dto.PairingSessionId,
                PairingToken: dto.PairingToken,
                ExpiresUtc: dto.ExpiresUtc,
                SourceDeviceId: settings.WindowsDeviceId,
                SourceDeviceName: settings.WindowsDeviceName,
                ManualCode: dto.ManualCode);

            string qrUri = PairingPayloadGenerator.ToQrUri(payload);
            _logger.Info("Relay", $"Initiated Relay pairing session (SessionId={dto.PairingSessionId}).");
            return new RelayPairingInitiationResult(true, payload, qrUri, null);
        }
        catch (Exception ex)
        {
            _logger.Warning("Relay", $"Pairing initiation error: {ex.GetType().Name}.");
            return new RelayPairingInitiationResult(false, null, null, "Could not reach Relay server to start pairing.");
        }
    }

    public async Task<RelayPairingStatusResult> GetPairingStatusAsync(
        RelaySettings settings,
        string accessToken,
        string pairingSessionId,
        CancellationToken cancellationToken = default)
    {
        if (!RelaySettings.TryNormalizeRelayUrl(settings.RelayUrl, settings.AllowInsecureLoopbackHttp, out string baseUrl, out string? error))
        {
            return new RelayPairingStatusResult(false, "Error", null, null, null, error);
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/v1/pairing/{Uri.EscapeDataString(pairingSessionId)}/status");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            using HttpResponseMessage resp = await _httpClient.SendAsync(req, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                return new RelayPairingStatusResult(false, "Error", null, null, null, $"Status check failed (HTTP {(int)resp.StatusCode}).");
            }

            PairingStatusDto? dto = await resp.Content.ReadFromJsonAsync<PairingStatusDto>(cancellationToken: cancellationToken);
            if (dto is null)
            {
                return new RelayPairingStatusResult(false, "Error", null, null, null, "Empty status response.");
            }

            return new RelayPairingStatusResult(true, dto.Status ?? "Unknown", dto.ExpiresUtc, dto.PairedIosDeviceId, dto.PairedIosDeviceName, null);
        }
        catch (Exception ex)
        {
            _logger.Warning("Relay", $"Pairing status check error: {ex.GetType().Name}.");
            return new RelayPairingStatusResult(false, "Error", null, null, null, "Could not check pairing status.");
        }
    }

    public async Task<bool> CancelPairingAsync(
        RelaySettings settings,
        string accessToken,
        string pairingSessionId,
        CancellationToken cancellationToken = default)
    {
        if (!RelaySettings.TryNormalizeRelayUrl(settings.RelayUrl, settings.AllowInsecureLoopbackHttp, out string baseUrl, out _))
        {
            return false;
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/pairing/{Uri.EscapeDataString(pairingSessionId)}/cancel");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using HttpResponseMessage resp = await _httpClient.SendAsync(req, cancellationToken);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> RevokeDeviceAsync(
        RelaySettings settings,
        string accessToken,
        string targetDeviceId,
        CancellationToken cancellationToken = default)
    {
        if (!RelaySettings.TryNormalizeRelayUrl(settings.RelayUrl, settings.AllowInsecureLoopbackHttp, out string baseUrl, out _))
        {
            return false;
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/devices/{Uri.EscapeDataString(targetDeviceId)}/revoke");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using HttpResponseMessage resp = await _httpClient.SendAsync(req, cancellationToken);
            _logger.Info("Relay", $"Revoke request for DeviceId={targetDeviceId} returned HTTP {(int)resp.StatusCode}.");
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.Warning("Relay", $"Device revocation error: {ex.GetType().Name}.");
            return false;
        }
    }

    public async Task<RelayTokenRotationResult> RotateWindowsTokenAsync(
        RelaySettings settings,
        string currentAccessToken,
        CancellationToken cancellationToken = default)
    {
        if (!RelaySettings.TryNormalizeRelayUrl(settings.RelayUrl, settings.AllowInsecureLoopbackHttp, out string baseUrl, out string? error)
            || string.IsNullOrWhiteSpace(settings.WindowsDeviceId))
        {
            return new RelayTokenRotationResult(false, null, error ?? "Windows device is not registered.");
        }

        try
        {
            using var req = new HttpRequestMessage(
                HttpMethod.Post,
                $"{baseUrl}/api/v1/devices/{Uri.EscapeDataString(settings.WindowsDeviceId)}/rotate-token");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", currentAccessToken);

            using HttpResponseMessage resp = await _httpClient.SendAsync(req, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                return new RelayTokenRotationResult(false, null, $"Token rotation failed (HTTP {(int)resp.StatusCode}).");
            }

            RotateDto? dto = await resp.Content.ReadFromJsonAsync<RotateDto>(cancellationToken: cancellationToken);
            if (dto is null || string.IsNullOrWhiteSpace(dto.AccessToken))
            {
                return new RelayTokenRotationResult(false, null, "Relay returned an invalid rotated token.");
            }

            _logger.Info("Relay", $"Rotated Relay access token for DeviceId={settings.WindowsDeviceId}.");
            return new RelayTokenRotationResult(true, dto.AccessToken, null);
        }
        catch (Exception ex)
        {
            _logger.Warning("Relay", $"Token rotation error: {ex.GetType().Name}.");
            return new RelayTokenRotationResult(false, null, "Could not rotate Relay access token.");
        }
    }

    public async Task<DeliveryTargetResult> SendNotificationAsync(
        CapturedNotification notification,
        RelaySettings settings,
        string accessToken,
        CancellationToken cancellationToken = default,
        Action<int, int, TimeSpan>? onRetryScheduled = null)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentNullException.ThrowIfNull(settings);

        if (!RelaySettings.TryNormalizeRelayUrl(settings.RelayUrl, settings.AllowInsecureLoopbackHttp, out string baseUrl, out string? urlError))
        {
            return new DeliveryTargetResult("relay", false, null, urlError ?? "Invalid Relay URL.", NtfyFailureKind.Permanent, false, 0);
        }

        if (!settings.IsPaired || string.IsNullOrWhiteSpace(accessToken))
        {
            return new DeliveryTargetResult("relay", false, null, "Relay device is not paired or missing credentials.", NtfyFailureKind.Permanent, false, 0);
        }

        NotificationSerializationResult serialized = NotificationProtocolV1Serializer.Serialize(
            notification,
            settings.WindowsDeviceId);
        if (!serialized.Success || serialized.Json is null)
        {
            return new DeliveryTargetResult("relay", false, null, serialized.ErrorMessage ?? "Protocol v1 serialization failed.", NtfyFailureKind.Permanent, false, 0);
        }

        int maxAttempts = _retryPolicy.MaxAttempts;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (cancellationToken.IsCancellationRequested || _isDisposed)
            {
                return new DeliveryTargetResult("relay", false, null, "Relay delivery canceled.", NtfyFailureKind.Canceled, false, attempt - 1);
            }

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/notifications")
                {
                    Content = new StringContent(serialized.Json, Encoding.UTF8, "application/json")
                };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

                using HttpResponseMessage resp = await _httpClient.SendAsync(req, cancellationToken);
                int status = (int)resp.StatusCode;
                if (resp.IsSuccessStatusCode)
                {
                    _logger.Info("Relay", $"Relay publish succeeded for {notification.NormalizedId} (HTTP {status}) [attempt {attempt}/{maxAttempts}].");
                    return new DeliveryTargetResult("relay", true, status, $"Delivered to Relay (HTTP {status}).", NtfyFailureKind.None, false, attempt);
                }

                NtfyFailureKind kind = NtfyRetryPolicy.ClassifyHttpStatus(status);
                if (kind == NtfyFailureKind.Permanent || attempt >= maxAttempts)
                {
                    return new DeliveryTargetResult("relay", false, status, $"Relay returned HTTP {status}.", kind, kind == NtfyFailureKind.Retryable, attempt);
                }

                TimeSpan delay = _retryPolicy.ComputeRetryDelay(attempt, _retryPolicy.ParseRetryAfter(resp.Headers.RetryAfter));
                onRetryScheduled?.Invoke(attempt + 1, maxAttempts, delay);
                await _retryPolicy.DelayAsync(delay, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || _isDisposed)
            {
                return new DeliveryTargetResult("relay", false, null, "Relay delivery canceled.", NtfyFailureKind.Canceled, false, attempt);
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                _logger.Warning("Relay", $"Transient Relay error on attempt {attempt}/{maxAttempts}: {ex.GetType().Name}.");
                TimeSpan delay = _retryPolicy.ComputeRetryDelay(attempt);
                onRetryScheduled?.Invoke(attempt + 1, maxAttempts, delay);
                await _retryPolicy.DelayAsync(delay, cancellationToken);
            }
            catch (Exception ex)
            {
                return new DeliveryTargetResult("relay", false, null, $"Relay delivery failed ({ex.GetType().Name}).", NtfyFailureKind.Retryable, true, attempt);
            }
        }

        return new DeliveryTargetResult("relay", false, null, "Relay delivery failed.", NtfyFailureKind.Retryable, true, maxAttempts);
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _httpClient.Dispose();
    }

    private sealed record RegisterResponseDto(string? DeviceId, string? AccessToken);
    private sealed record InitiatePairingDto(string? PairingSessionId, string? PairingToken, string? ManualCode, DateTimeOffset ExpiresUtc);
    private sealed record PairingStatusDto(string? Status, DateTimeOffset? ExpiresUtc, string? PairedIosDeviceId, string? PairedIosDeviceName);
    private sealed record PairedPeerSummaryDto(bool IsPaired, string? PairedDeviceId, string? PairedDeviceName, string? PairedDeviceStatus);
    private sealed record RotateDto(string? AccessToken);
}
