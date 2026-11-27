using Synora.Configuration;
using Synora.Models;

namespace Synora.Services;

/// <summary>
/// Result of validating a delivery target's configuration before attempting outbound delivery.
/// </summary>
public sealed record DeliveryConfigurationValidation(
    bool IsValid,
    string? ErrorMessage);

/// <summary>
/// Transport-independent result of delivering a captured notification to a downstream target.
/// </summary>
public sealed record DeliveryTargetResult(
    string TargetName,
    bool Success,
    int? HttpStatusCode,
    string Message,
    NtfyFailureKind FailureKind,
    bool IsTransientFailure,
    int AttemptCount)
{
    public bool IsCanceled => FailureKind == NtfyFailureKind.Canceled;

    public static DeliveryTargetResult FromNtfy(string targetName, NtfyDeliveryResult ntfyResult)
    {
        ArgumentNullException.ThrowIfNull(ntfyResult);
        return new DeliveryTargetResult(
            TargetName: targetName,
            Success: ntfyResult.Success,
            HttpStatusCode: ntfyResult.HttpStatusCode,
            Message: ntfyResult.Message,
            FailureKind: ntfyResult.FailureKind,
            IsTransientFailure: ntfyResult.IsTransientFailure,
            AttemptCount: ntfyResult.AttemptCount);
    }
}

/// <summary>
/// Transport-independent abstraction for outbound notification delivery targets (e.g., ntfy or Synora Relay).
/// </summary>
public interface INotificationDeliveryTarget
{
    string TargetName { get; }

    DeliveryConfigurationValidation ValidateConfiguration();

    Task<DeliveryTargetResult> DeliverAsync(
        CapturedNotification notification,
        CancellationToken cancellationToken = default,
        Action<int, int, TimeSpan>? onRetryScheduled = null);
}

/// <summary>
/// Thin adapter exposing the existing NtfyDeliveryService through INotificationDeliveryTarget
/// without altering existing ntfy retry, auth, or privacy behavior.
/// </summary>
public sealed class NtfyDeliveryTargetAdapter : INotificationDeliveryTarget
{
    private readonly NtfyDeliveryService _deliveryService;
    private readonly Func<(NtfySettings Settings, string? BearerToken)> _settingsAccessor;

    public NtfyDeliveryTargetAdapter(
        NtfyDeliveryService deliveryService,
        Func<(NtfySettings Settings, string? BearerToken)> settingsAccessor)
    {
        _deliveryService = deliveryService ?? throw new ArgumentNullException(nameof(deliveryService));
        _settingsAccessor = settingsAccessor ?? throw new ArgumentNullException(nameof(settingsAccessor));
    }

    public string TargetName => "ntfy";

    public DeliveryConfigurationValidation ValidateConfiguration()
    {
        (NtfySettings settings, string? token) = _settingsAccessor();
        if (!settings.IsForwardingEnabled)
        {
            return new DeliveryConfigurationValidation(false, "Outbound forwarding is disabled.");
        }

        bool hasToken = settings.AuthMode != NtfyAuthMode.BearerToken || !string.IsNullOrWhiteSpace(token);
        bool valid = settings.TryValidateForDelivery(hasToken, out string? error);
        return new DeliveryConfigurationValidation(valid, error);
    }

    public async Task<DeliveryTargetResult> DeliverAsync(
        CapturedNotification notification,
        CancellationToken cancellationToken = default,
        Action<int, int, TimeSpan>? onRetryScheduled = null)
    {
        ArgumentNullException.ThrowIfNull(notification);

        if (cancellationToken.IsCancellationRequested)
        {
            return new DeliveryTargetResult(
                TargetName,
                Success: false,
                HttpStatusCode: null,
                Message: "Delivery was canceled.",
                FailureKind: NtfyFailureKind.Canceled,
                IsTransientFailure: false,
                AttemptCount: 0);
        }

        (NtfySettings settings, string? token) = _settingsAccessor();
        NtfyDeliveryResult result = await _deliveryService.SendNotificationAsync(
            notification,
            settings,
            token,
            cancellationToken,
            onRetryScheduled);

        return DeliveryTargetResult.FromNtfy(TargetName, result);
    }
}
