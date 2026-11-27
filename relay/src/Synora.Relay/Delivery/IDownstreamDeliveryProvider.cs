using System.Text.Json.Serialization;
using Synora.Relay.Models;

namespace Synora.Relay.Delivery;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeliveryStateKind
{
    Unknown = 0,
    AcceptedByMock = 1,
    AcceptedByApns = 2,
    Rejected = 3,
    Expired = 4,
    Failed = 5
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DownstreamErrorCategory
{
    None = 0,
    ConfigurationError = 1,
    InvalidDeviceToken = 2,
    UnregisteredDevice = 3,
    AuthenticationError = 4,
    ExpiredProviderToken = 5,
    InvalidPayload = 6,
    PayloadTooLarge = 7,
    RateLimited = 8,
    ServiceUnavailable = 9,
    Timeout = 10,
    NetworkError = 11,
    Canceled = 12,
    Expired = 13,
    Unknown = 14
}

public sealed record DownstreamDeliveryOutcome(
    bool Success,
    string ProviderName,
    string StatusMessage,
    bool IsTransientError = false,
    DeliveryStateKind DeliveryState = DeliveryStateKind.AcceptedByMock,
    DownstreamErrorCategory ErrorCategory = DownstreamErrorCategory.None,
    int? HttpStatusCode = null);

/// <summary>
/// Downstream push delivery abstraction (MockDownstream for dev/tests; ApnsDownstreamDeliveryProvider for APNs).
/// </summary>
public interface IDownstreamDeliveryProvider
{
    string ProviderName { get; }
    bool IsConfigured { get; }

    Task<DownstreamDeliveryOutcome> DeliverAsync(
        RegisteredDeviceRecord targetIosDevice,
        NotificationProtocolV1Dto notification,
        CancellationToken cancellationToken);
}

public sealed class ApnsOptions
{
    public bool Enabled { get; set; }
    public bool UseSandbox { get; set; } = true;
    public string TeamId { get; set; } = string.Empty;
    public string KeyId { get; set; } = string.Empty;
    public string BundleId { get; set; } = "com.synora.ios";
    public string PrivateKeyPath { get; set; } = string.Empty;
    public string? PrivateKeyPem { get; set; }
    public string? EndpointOverride { get; set; }
}

/// <summary>
/// Development &amp; test downstream provider recording metadata-only delivery events without calling Apple APNs.
/// Never logs notification titles, bodies, or device tokens.
/// </summary>
public sealed class MockDownstreamDeliveryProvider : IDownstreamDeliveryProvider
{
    private readonly ILogger<MockDownstreamDeliveryProvider> _logger;
    private readonly Lock _lock = new();
    private readonly List<(string MessageId, string TargetDeviceId, DateTimeOffset DeliveredUtc)> _dispatched = [];

    public MockDownstreamDeliveryProvider(ILogger<MockDownstreamDeliveryProvider> logger)
    {
        _logger = logger;
    }

    public string ProviderName => "MockDownstream";
    public bool IsConfigured => true;

    public IReadOnlyList<(string MessageId, string TargetDeviceId, DateTimeOffset DeliveredUtc)> DispatchedRecords
    {
        get
        {
            lock (_lock)
            {
                return _dispatched.ToList();
            }
        }
    }

    public Task<DownstreamDeliveryOutcome> DeliverAsync(
        RegisteredDeviceRecord targetIosDevice,
        NotificationProtocolV1Dto notification,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_lock)
        {
            _dispatched.Add((notification.MessageId!, targetIosDevice.DeviceId, DateTimeOffset.UtcNow));
        }

        _logger.LogInformation(
            "Mock downstream delivery accepted MessageId={MessageId} NotificationId={NotificationId} TargetDeviceId={TargetDeviceId}.",
            notification.MessageId,
            notification.NotificationId,
            targetIosDevice.DeviceId);

        return Task.FromResult(new DownstreamDeliveryOutcome(
            Success: true,
            ProviderName: ProviderName,
            StatusMessage: "Accepted by mock downstream provider (APNs not configured).",
            DeliveryState: DeliveryStateKind.AcceptedByMock));
    }
}
