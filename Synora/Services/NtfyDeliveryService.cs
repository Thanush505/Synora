using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Synora.Configuration;
using Synora.Logging;
using Synora.Models;

namespace Synora.Services;

/// <summary>
/// Outcome of an outbound ntfy HTTP publishing operation (including bounded retries when applicable).
/// </summary>
public sealed record NtfyDeliveryResult(
    bool Success,
    int? HttpStatusCode,
    string Message,
    bool IsTransientFailure,
    NtfyFailureKind FailureKind = NtfyFailureKind.None,
    int AttemptCount = 1,
    TimeSpan? RetryAfterDelay = null)
{
    public bool IsCanceled => FailureKind == NtfyFailureKind.Canceled;
}

/// <summary>
/// Sends normalized notifications and explicit user-triggered test alerts to an ntfy HTTP endpoint,
/// with bounded retry resilience, per-request Bearer token authentication, and redirect-leakage protection.
/// </summary>
public sealed class NtfyDeliveryService : IDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private readonly AppLogger _logger;
    private readonly HttpClient _httpClient;
    private readonly NtfyRetryPolicy _retryPolicy;
    private bool _isDisposed;

    public NtfyDeliveryService(
        AppLogger logger,
        HttpMessageHandler? httpMessageHandler = null,
        TimeSpan? timeout = null,
        NtfyRetryPolicy? retryPolicy = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _retryPolicy = retryPolicy ?? NtfyRetryPolicy.Default;

        HttpMessageHandler handler = httpMessageHandler ?? new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(45),
            // Prevent credentials in Authorization headers from ever being forwarded across HTTP redirects.
            AllowAutoRedirect = false
        };

        _httpClient = new HttpClient(handler, disposeHandler: httpMessageHandler is null)
        {
            Timeout = timeout ?? DefaultTimeout
        };
        _httpClient.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("Synora", AppMetadata.ReleaseVersion));
    }

    public Task<NtfyDeliveryResult> SendNotificationAsync(
        CapturedNotification notification,
        NtfySettings settings,
        string? bearerToken = null,
        CancellationToken cancellationToken = default,
        Action<int, int, TimeSpan>? onRetryScheduled = null)
    {
        ArgumentNullException.ThrowIfNull(notification);
        ArgumentNullException.ThrowIfNull(settings);

        NtfyPublishPayload payload = BuildNotificationPayload(notification, settings.Topic);
        return PublishWithRetryAsync(
            settings,
            bearerToken,
            payload,
            $"notification {notification.NormalizedId}",
            _retryPolicy.MaxAttempts,
            onRetryScheduled,
            cancellationToken);
    }

    public Task<NtfyDeliveryResult> SendTestNotificationAsync(
        NtfySettings settings,
        string? bearerToken = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var payload = new NtfyPublishPayload(
            Topic: settings.Topic.Trim(),
            Title: "Synora Test Notification",
            Message: $"Test notification sent from Synora at {DateTimeOffset.Now:HH:mm:ss}. Your ntfy outbound delivery configuration is working.");

        return PublishWithRetryAsync(
            settings,
            bearerToken,
            payload,
            "test notification",
            maxAttempts: 1,
            onRetryScheduled: null,
            cancellationToken);
    }

    private async Task<NtfyDeliveryResult> PublishWithRetryAsync(
        NtfySettings settings,
        string? bearerToken,
        NtfyPublishPayload payload,
        string diagnosticLabel,
        int maxAttempts,
        Action<int, int, TimeSpan>? onRetryScheduled,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);

        if (!NtfySettings.TryNormalizeAndValidate(
            isForwardingEnabled: true,
            settings.ServerUrl,
            settings.Topic,
            requireTopic: true,
            out NtfySettings validated,
            out string? validationError,
            settings.AuthMode,
            hasStoredToken: settings.HasStoredToken))
        {
            return new NtfyDeliveryResult(
                false,
                null,
                validationError ?? "Invalid ntfy configuration.",
                IsTransientFailure: false,
                FailureKind: NtfyFailureKind.Permanent,
                AttemptCount: 0);
        }

        string? validatedToken = null;
        if (validated.AuthMode == NtfyAuthMode.BearerToken)
        {
            if (!NtfySettings.TryValidateToken(bearerToken, out string parsedToken, out string? tokenError))
            {
                _logger.Warning("Delivery", $"Aborted {diagnosticLabel}: Bearer authentication enabled without a valid token.");
                return new NtfyDeliveryResult(
                    false,
                    null,
                    tokenError ?? "Bearer Token authentication is enabled, but no valid access token is available.",
                    IsTransientFailure: false,
                    FailureKind: NtfyFailureKind.Permanent,
                    AttemptCount: 0);
            }

            validatedToken = parsedToken;
        }

        NtfyPublishPayload finalPayload = payload with { Topic = validated.Topic };
        var endpoint = new Uri($"{validated.ServerUrl}/", UriKind.Absolute);
        string serializedJson = JsonSerializer.Serialize(finalPayload);

        int effectiveMaxAttempts = Math.Max(1, maxAttempts);
        NtfyDeliveryResult? lastResult = null;

        for (int attempt = 1; attempt <= effectiveMaxAttempts; attempt++)
        {
            if (cancellationToken.IsCancellationRequested || _isDisposed)
            {
                _logger.Info("Delivery", $"ntfy publish canceled before attempt {attempt}/{effectiveMaxAttempts} for {diagnosticLabel}.");
                return new NtfyDeliveryResult(
                    false,
                    null,
                    "ntfy delivery was canceled.",
                    IsTransientFailure: false,
                    FailureKind: NtfyFailureKind.Canceled,
                    AttemptCount: attempt - 1);
            }

            NtfyDeliveryResult attemptResult = await ExecuteSingleAttemptAsync(
                endpoint,
                serializedJson,
                validatedToken,
                diagnosticLabel,
                attempt,
                effectiveMaxAttempts,
                cancellationToken);

            lastResult = attemptResult;

            if (attemptResult.Success)
            {
                return attemptResult;
            }

            if (attemptResult.FailureKind == NtfyFailureKind.Canceled)
            {
                return attemptResult;
            }

            if (attemptResult.FailureKind == NtfyFailureKind.Permanent)
            {
                return attemptResult;
            }

            // FailureKind == Retryable
            if (attempt >= effectiveMaxAttempts)
            {
                if (effectiveMaxAttempts > 1)
                {
                    string statusTag = attemptResult.HttpStatusCode.HasValue
                        ? $"HTTP {attemptResult.HttpStatusCode.Value}"
                        : "network/timeout";
                    _logger.Warning(
                        "Delivery",
                        $"ntfy publish retry exhausted after {attempt}/{effectiveMaxAttempts} attempts for {diagnosticLabel} (last failure: {statusTag}).");
                }

                return attemptResult;
            }

            TimeSpan retryDelay = _retryPolicy.ComputeRetryDelay(attempt, attemptResult.RetryAfterDelay);
            int nextAttempt = attempt + 1;
            string reasonTag = attemptResult.HttpStatusCode.HasValue
                ? $"HTTP {attemptResult.HttpStatusCode.Value}"
                : "transient network/timeout";

            _logger.Info(
                "Delivery",
                $"Scheduling retry (attempt {nextAttempt}/{effectiveMaxAttempts}) for {diagnosticLabel} after {retryDelay.TotalMilliseconds:F0} ms due to {reasonTag}.");

            onRetryScheduled?.Invoke(nextAttempt, effectiveMaxAttempts, retryDelay);

            try
            {
                await _retryPolicy.DelayAsync(retryDelay, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || _isDisposed)
            {
                _logger.Info(
                    "Delivery",
                    $"ntfy retry delay canceled before attempt {nextAttempt}/{effectiveMaxAttempts} for {diagnosticLabel}.");
                return new NtfyDeliveryResult(
                    false,
                    attemptResult.HttpStatusCode,
                    "ntfy delivery was canceled during retry backoff.",
                    IsTransientFailure: false,
                    FailureKind: NtfyFailureKind.Canceled,
                    AttemptCount: attempt);
            }
        }

        return lastResult ?? new NtfyDeliveryResult(
            false,
            null,
            "ntfy delivery failed.",
            IsTransientFailure: false,
            FailureKind: NtfyFailureKind.Permanent,
            AttemptCount: effectiveMaxAttempts);
    }

    private async Task<NtfyDeliveryResult> ExecuteSingleAttemptAsync(
        Uri endpoint,
        string serializedJson,
        string? validatedToken,
        string diagnosticLabel,
        int attempt,
        int maxAttempts,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(serializedJson, Encoding.UTF8, "application/json")
            };

            // Attach Bearer token per request only; never store secrets on shared DefaultRequestHeaders.
            if (validatedToken is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", validatedToken);
            }

            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
            int statusCode = (int)response.StatusCode;

            if (response.IsSuccessStatusCode)
            {
                string attemptInfo = maxAttempts > 1 ? $" [attempt {attempt}/{maxAttempts}]" : string.Empty;
                _logger.Info("Delivery", $"ntfy publish succeeded for {diagnosticLabel} (HTTP {statusCode}){attemptInfo}.");
                return new NtfyDeliveryResult(
                    true,
                    statusCode,
                    $"Delivered successfully (HTTP {statusCode}).",
                    IsTransientFailure: false,
                    FailureKind: NtfyFailureKind.None,
                    AttemptCount: attempt);
            }

            if (statusCode is >= 300 and < 400)
            {
                _logger.Warning("Delivery", $"ntfy publish rejected redirect for {diagnosticLabel} on attempt {attempt}/{maxAttempts} (HTTP {statusCode}; classification=Permanent).");
                return new NtfyDeliveryResult(
                    false,
                    statusCode,
                    $"ntfy server returned a redirect (HTTP {statusCode}). Redirects are disabled to protect credentials.",
                    IsTransientFailure: false,
                    FailureKind: NtfyFailureKind.Permanent,
                    AttemptCount: attempt);
            }

            NtfyFailureKind classification = NtfyRetryPolicy.ClassifyHttpStatus(statusCode);
            bool isRetryable = classification == NtfyFailureKind.Retryable;
            TimeSpan? retryAfter = isRetryable ? _retryPolicy.ParseRetryAfter(response.Headers.RetryAfter) : null;
            string errorMessage = MapHttpError(response.StatusCode, statusCode);

            _logger.Warning(
                "Delivery",
                $"ntfy publish failed for {diagnosticLabel} on attempt {attempt}/{maxAttempts} (HTTP {statusCode}; classification={classification}).");

            return new NtfyDeliveryResult(
                false,
                statusCode,
                errorMessage,
                IsTransientFailure: isRetryable,
                FailureKind: classification,
                AttemptCount: attempt,
                RetryAfterDelay: retryAfter);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || _isDisposed)
        {
            _logger.Info("Delivery", $"ntfy publish canceled during attempt {attempt}/{maxAttempts} for {diagnosticLabel}.");
            return new NtfyDeliveryResult(
                false,
                null,
                "ntfy delivery was canceled.",
                IsTransientFailure: false,
                FailureKind: NtfyFailureKind.Canceled,
                AttemptCount: attempt);
        }
        catch (TaskCanceledException)
        {
            _logger.Warning("Delivery", $"ntfy publish timed out on attempt {attempt}/{maxAttempts} for {diagnosticLabel} (classification=Retryable).");
            return new NtfyDeliveryResult(
                false,
                null,
                "ntfy request timed out. Check your network or server URL.",
                IsTransientFailure: true,
                FailureKind: NtfyFailureKind.Retryable,
                AttemptCount: attempt);
        }
        catch (HttpRequestException ex) when (ex.InnerException is AuthenticationException)
        {
            _logger.Error("Delivery", $"TLS/SSL failure during ntfy publish on attempt {attempt}/{maxAttempts} for {diagnosticLabel} (classification=Permanent).", ex);
            return new NtfyDeliveryResult(
                false,
                null,
                "TLS/HTTPS validation failed while connecting to the ntfy server.",
                IsTransientFailure: false,
                FailureKind: NtfyFailureKind.Permanent,
                AttemptCount: attempt);
        }
        catch (HttpRequestException ex)
        {
            int? status = ex.StatusCode.HasValue ? (int)ex.StatusCode.Value : null;
            NtfyFailureKind classification = status.HasValue
                ? NtfyRetryPolicy.ClassifyHttpStatus(status.Value)
                : NtfyFailureKind.Retryable;
            bool isRetryable = classification == NtfyFailureKind.Retryable;

            _logger.Warning("Delivery", $"Network failure during ntfy publish on attempt {attempt}/{maxAttempts} for {diagnosticLabel} (classification={classification}; error={ex.GetType().Name}).");
            return new NtfyDeliveryResult(
                false,
                status,
                "Could not reach the ntfy server. Check your internet connection and server URL.",
                IsTransientFailure: isRetryable,
                FailureKind: classification,
                AttemptCount: attempt);
        }
        catch (Exception ex)
        {
            _logger.Error("Delivery", $"Unexpected error during ntfy publish on attempt {attempt}/{maxAttempts} for {diagnosticLabel} (classification=Permanent).", ex);
            return new NtfyDeliveryResult(
                false,
                null,
                $"Unexpected delivery failure ({ex.GetType().Name}).",
                IsTransientFailure: false,
                FailureKind: NtfyFailureKind.Permanent,
                AttemptCount: attempt);
        }
    }

    private static NtfyPublishPayload BuildNotificationPayload(CapturedNotification notification, string rawTopic)
    {
        string source = notification.DisplaySource;
        string? titleText = notification.Title;
        string? bodyText = notification.Body;

        string ntfyTitle;
        string ntfyMessage;

        if (!string.IsNullOrWhiteSpace(titleText) && !string.IsNullOrWhiteSpace(bodyText))
        {
            ntfyTitle = $"{source}: {titleText}";
            ntfyMessage = bodyText;
        }
        else if (!string.IsNullOrWhiteSpace(titleText))
        {
            ntfyTitle = source;
            ntfyMessage = titleText;
        }
        else
        {
            ntfyTitle = source;
            ntfyMessage = !string.IsNullOrWhiteSpace(bodyText)
                ? bodyText
                : "(Notification)";
        }

        return new NtfyPublishPayload(
            Topic: rawTopic.Trim(),
            Title: ntfyTitle,
            Message: ntfyMessage);
    }

    private static string MapHttpError(HttpStatusCode status, int statusCode) => status switch
    {
        HttpStatusCode.Unauthorized =>
            "Authentication failed (HTTP 401): the ntfy server rejected the Bearer access token.",
        HttpStatusCode.Forbidden =>
            "Access denied (HTTP 403): the ntfy access token lacks permission for this topic.",
        HttpStatusCode.NotFound =>
            $"ntfy publish endpoint was not found (HTTP {statusCode}). Check the server URL.",
        HttpStatusCode.RequestTimeout =>
            $"ntfy server timed out waiting for the request (HTTP {statusCode}).",
        HttpStatusCode.TooManyRequests =>
            $"ntfy server rate-limited the request (HTTP {statusCode}).",
        _ when statusCode >= 500 =>
            $"ntfy server returned a temporary server error (HTTP {statusCode}).",
        _ =>
            $"ntfy server rejected the request (HTTP {statusCode})."
    };

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _httpClient.Dispose();
    }

    private sealed record NtfyPublishPayload(
        [property: JsonPropertyName("topic")] string Topic,
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("message")] string Message);
}
