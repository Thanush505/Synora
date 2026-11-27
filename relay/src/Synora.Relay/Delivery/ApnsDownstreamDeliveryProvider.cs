using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Synora.Relay.Models;

namespace Synora.Relay.Delivery;

/// <summary>
/// Real Apple Push Notification service (APNs) HTTP/2 downstream provider.
/// Uses ES256 token-based (.p8) authentication and strictly distinguishes APNs acceptance
/// from on-device user display. Never logs device tokens, private keys, JWTs, or notification content.
/// </summary>
public sealed class ApnsDownstreamDeliveryProvider : IDownstreamDeliveryProvider, IDisposable
{
    private const string SandboxEndpoint = "https://api.sandbox.push.apple.com";
    private const string ProductionEndpoint = "https://api.push.apple.com";

    private readonly IOptions<ApnsOptions> _options;
    private readonly ApnsJwtTokenProvider _jwtProvider;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly ILogger<ApnsDownstreamDeliveryProvider> _logger;

    public ApnsDownstreamDeliveryProvider(
        IOptions<ApnsOptions> options,
        ApnsJwtTokenProvider jwtProvider,
        ILogger<ApnsDownstreamDeliveryProvider> logger,
        HttpMessageHandler? httpMessageHandler = null,
        TimeSpan? timeout = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _jwtProvider = jwtProvider ?? throw new ArgumentNullException(nameof(jwtProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        HttpMessageHandler handler = httpMessageHandler ?? new SocketsHttpHandler
        {
            EnableMultipleHttp2Connections = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AllowAutoRedirect = false
        };

        _httpClient = new HttpClient(handler, disposeHandler: httpMessageHandler is null)
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(10)
        };
        _ownsHttpClient = true;
    }

    public string ProviderName => "APNs";
    public bool IsConfigured => ApnsJwtTokenProvider.ValidateOptions(_options.Value, out _);

    public async Task<DownstreamDeliveryOutcome> DeliverAsync(
        RegisteredDeviceRecord targetIosDevice,
        NotificationProtocolV1Dto notification,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targetIosDevice);
        ArgumentNullException.ThrowIfNull(notification);

        ApnsOptions cfg = _options.Value;
        if (!ApnsJwtTokenProvider.ValidateOptions(cfg, out string? configError))
        {
            return new DownstreamDeliveryOutcome(
                Success: false,
                ProviderName: ProviderName,
                StatusMessage: configError ?? "APNs is not configured.",
                DeliveryState: DeliveryStateKind.Failed,
                ErrorCategory: DownstreamErrorCategory.ConfigurationError);
        }

        if (string.IsNullOrWhiteSpace(targetIosDevice.ApnsDeviceToken))
        {
            return new DownstreamDeliveryOutcome(
                Success: false,
                ProviderName: ProviderName,
                StatusMessage: "Paired iOS device has not registered an APNs device token.",
                DeliveryState: DeliveryStateKind.Rejected,
                ErrorCategory: DownstreamErrorCategory.InvalidDeviceToken);
        }

        if (notification.Timestamps is not null && DateTimeOffset.UtcNow >= notification.Timestamps.ExpiresUtc)
        {
            return new DownstreamDeliveryOutcome(
                Success: false,
                ProviderName: ProviderName,
                StatusMessage: "Notification expired before APNs submission.",
                DeliveryState: DeliveryStateKind.Expired,
                ErrorCategory: DownstreamErrorCategory.Expired);
        }

        ApnsPayloadMapResult mapped = ApnsPayloadMapper.Map(notification);
        if (!mapped.Success || mapped.JsonPayload is null)
        {
            return new DownstreamDeliveryOutcome(
                Success: false,
                ProviderName: ProviderName,
                StatusMessage: mapped.ErrorMessage ?? "Invalid APNs payload.",
                DeliveryState: DeliveryStateKind.Rejected,
                ErrorCategory: DownstreamErrorCategory.PayloadTooLarge);
        }

        string jwt;
        try
        {
            jwt = _jwtProvider.GetOrCreateToken(cfg);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "APNs JWT generation failed for MessageId={MessageId}.", notification.MessageId);
            return new DownstreamDeliveryOutcome(
                Success: false,
                ProviderName: ProviderName,
                StatusMessage: "APNs provider authentication token generation failed.",
                DeliveryState: DeliveryStateKind.Failed,
                ErrorCategory: DownstreamErrorCategory.AuthenticationError);
        }

        string baseEndpoint = !string.IsNullOrWhiteSpace(cfg.EndpointOverride)
            ? cfg.EndpointOverride.TrimEnd('/')
            : (cfg.UseSandbox ? SandboxEndpoint : ProductionEndpoint);

        string deviceToken = targetIosDevice.ApnsDeviceToken.Trim();
        var uri = new Uri($"{baseEndpoint}/3/device/{deviceToken}", UriKind.Absolute);

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Content = new StringContent(mapped.JsonPayload, Encoding.UTF8, "application/json")
        };

        request.Headers.Authorization = new AuthenticationHeaderValue("bearer", jwt);
        request.Headers.TryAddWithoutValidation("apns-topic", cfg.BundleId.Trim());
        request.Headers.TryAddWithoutValidation("apns-push-type", "alert");
        request.Headers.TryAddWithoutValidation("apns-priority", "10");

        if (notification.Timestamps is not null)
        {
            request.Headers.TryAddWithoutValidation(
                "apns-expiration",
                notification.Timestamps.ExpiresUtc.ToUnixTimeSeconds().ToString());
        }

        if (Guid.TryParse(notification.MessageId, out Guid apnsUuid))
        {
            request.Headers.TryAddWithoutValidation("apns-id", apnsUuid.ToString("D"));
        }

        try
        {
            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
            int statusCode = (int)response.StatusCode;

            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation(
                    "APNs accepted push for MessageId={MessageId} TargetDeviceId={TargetDeviceId} (HTTP {StatusCode}).",
                    notification.MessageId,
                    targetIosDevice.DeviceId,
                    statusCode);

                return new DownstreamDeliveryOutcome(
                    Success: true,
                    ProviderName: ProviderName,
                    StatusMessage: $"Accepted by APNs (HTTP {statusCode}).",
                    DeliveryState: DeliveryStateKind.AcceptedByApns,
                    ErrorCategory: DownstreamErrorCategory.None,
                    HttpStatusCode: statusCode);
            }

            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            string? apnsReason = ExtractApnsReason(responseBody);
            (DownstreamErrorCategory category, DeliveryStateKind state, bool transient) = ClassifyApnsFailure(statusCode, apnsReason);

            if (category == DownstreamErrorCategory.ExpiredProviderToken)
            {
                _jwtProvider.InvalidateCache();
            }

            _logger.LogWarning(
                "APNs rejected push for MessageId={MessageId} TargetDeviceId={TargetDeviceId}: HTTP {StatusCode}, Reason={Reason}, Category={Category}.",
                notification.MessageId,
                targetIosDevice.DeviceId,
                statusCode,
                apnsReason ?? "Unknown",
                category);

            return new DownstreamDeliveryOutcome(
                Success: false,
                ProviderName: ProviderName,
                StatusMessage: $"APNs rejected request (HTTP {statusCode}: {apnsReason ?? "Unknown"}).",
                IsTransientError: transient,
                DeliveryState: state,
                ErrorCategory: category,
                HttpStatusCode: statusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DownstreamDeliveryOutcome(
                Success: false,
                ProviderName: ProviderName,
                StatusMessage: "APNs delivery canceled.",
                DeliveryState: DeliveryStateKind.Failed,
                ErrorCategory: DownstreamErrorCategory.Canceled);
        }
        catch (TaskCanceledException)
        {
            return new DownstreamDeliveryOutcome(
                Success: false,
                ProviderName: ProviderName,
                StatusMessage: "APNs request timed out.",
                IsTransientError: true,
                DeliveryState: DeliveryStateKind.Failed,
                ErrorCategory: DownstreamErrorCategory.Timeout);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("APNs network error for MessageId={MessageId}: {ErrorType}.", notification.MessageId, ex.GetType().Name);
            return new DownstreamDeliveryOutcome(
                Success: false,
                ProviderName: ProviderName,
                StatusMessage: "Network failure communicating with APNs.",
                IsTransientError: true,
                DeliveryState: DeliveryStateKind.Failed,
                ErrorCategory: DownstreamErrorCategory.NetworkError);
        }
    }

    public static (DownstreamErrorCategory Category, DeliveryStateKind State, bool IsTransient) ClassifyApnsFailure(
        int statusCode,
        string? reason)
    {
        if (string.Equals(reason, "Unregistered", StringComparison.OrdinalIgnoreCase) || statusCode == 410)
        {
            return (DownstreamErrorCategory.UnregisteredDevice, DeliveryStateKind.Rejected, false);
        }

        if (string.Equals(reason, "BadDeviceToken", StringComparison.OrdinalIgnoreCase)
            || string.Equals(reason, "DeviceTokenNotForTopic", StringComparison.OrdinalIgnoreCase))
        {
            return (DownstreamErrorCategory.InvalidDeviceToken, DeliveryStateKind.Rejected, false);
        }

        if (string.Equals(reason, "ExpiredProviderToken", StringComparison.OrdinalIgnoreCase))
        {
            return (DownstreamErrorCategory.ExpiredProviderToken, DeliveryStateKind.Failed, true);
        }

        if (string.Equals(reason, "InvalidProviderToken", StringComparison.OrdinalIgnoreCase) || statusCode == 403)
        {
            return (DownstreamErrorCategory.AuthenticationError, DeliveryStateKind.Rejected, false);
        }

        if (string.Equals(reason, "PayloadTooLarge", StringComparison.OrdinalIgnoreCase) || statusCode == 413)
        {
            return (DownstreamErrorCategory.PayloadTooLarge, DeliveryStateKind.Rejected, false);
        }

        if (statusCode == 429 || string.Equals(reason, "TooManyRequests", StringComparison.OrdinalIgnoreCase))
        {
            return (DownstreamErrorCategory.RateLimited, DeliveryStateKind.Failed, true);
        }

        if (statusCode >= 500 || string.Equals(reason, "ServiceUnavailable", StringComparison.OrdinalIgnoreCase))
        {
            return (DownstreamErrorCategory.ServiceUnavailable, DeliveryStateKind.Failed, true);
        }

        if (statusCode == 400)
        {
            return (DownstreamErrorCategory.InvalidPayload, DeliveryStateKind.Rejected, false);
        }

        return (DownstreamErrorCategory.Unknown, DeliveryStateKind.Failed, false);
    }

    private static string? ExtractApnsReason(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return null;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(responseBody);
            return doc.RootElement.TryGetProperty("reason", out JsonElement reason)
                ? reason.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
