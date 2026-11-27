using Synora.Configuration;
using Synora.Models;

namespace Synora.Services;

/// <summary>
/// INotificationDeliveryTarget implementation for Synora.Relay using Protocol v1.
/// </summary>
public sealed class RelayDeliveryTarget : INotificationDeliveryTarget
{
    private readonly RelayDeliveryService _relayService;
    private readonly Func<(RelaySettings Settings, string? AccessToken)> _stateAccessor;

    public RelayDeliveryTarget(
        RelayDeliveryService relayService,
        Func<(RelaySettings Settings, string? AccessToken)> stateAccessor)
    {
        _relayService = relayService ?? throw new ArgumentNullException(nameof(relayService));
        _stateAccessor = stateAccessor ?? throw new ArgumentNullException(nameof(stateAccessor));
    }

    public string TargetName => "relay";

    public DeliveryConfigurationValidation ValidateConfiguration()
    {
        (RelaySettings settings, string? token) = _stateAccessor();

        if (!settings.IsRelayForwardingEnabled)
        {
            return new DeliveryConfigurationValidation(false, "Relay forwarding to iPhone is disabled.");
        }

        if (!RelaySettings.TryNormalizeRelayUrl(
            settings.RelayUrl,
            settings.AllowInsecureLoopbackHttp,
            out _,
            out string? urlError))
        {
            return new DeliveryConfigurationValidation(false, urlError);
        }

        if (string.IsNullOrWhiteSpace(settings.WindowsDeviceId) || string.IsNullOrWhiteSpace(token))
        {
            return new DeliveryConfigurationValidation(false, "Windows device is not registered with the Relay.");
        }

        if (string.IsNullOrWhiteSpace(settings.PairedIosDeviceId))
        {
            return new DeliveryConfigurationValidation(false, "No iPhone is currently paired with this Windows PC.");
        }

        return new DeliveryConfigurationValidation(true, null);
    }

    public Task<DeliveryTargetResult> DeliverAsync(
        CapturedNotification notification,
        CancellationToken cancellationToken = default,
        Action<int, int, TimeSpan>? onRetryScheduled = null)
    {
        ArgumentNullException.ThrowIfNull(notification);

        DeliveryConfigurationValidation validation = ValidateConfiguration();
        if (!validation.IsValid)
        {
            return Task.FromResult(new DeliveryTargetResult(
                TargetName,
                Success: false,
                HttpStatusCode: null,
                Message: validation.ErrorMessage ?? "Relay target configuration is incomplete.",
                FailureKind: NtfyFailureKind.Permanent,
                IsTransientFailure: false,
                AttemptCount: 0));
        }

        (RelaySettings settings, string? token) = _stateAccessor();
        return _relayService.SendNotificationAsync(
            notification,
            settings,
            token!,
            cancellationToken,
            onRetryScheduled);
    }
}
