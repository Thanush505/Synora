using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Synora.Models;

namespace Synora.Protocol;

/// <summary>
/// Configurable UTF-8 byte budget and expiration policy for Synora Notification Protocol v1 payloads.
/// Default budget (3,584 bytes) leaves headroom below Apple APNs's 4,096-byte hard payload limit.
/// </summary>
public sealed record NotificationPayloadSizePolicy(
    int MaxPayloadBytes = 3584,
    TimeSpan? ExpirationTtl = null)
{
    public const int ApnsHardLimitBytes = 4096;
    public static NotificationPayloadSizePolicy Default { get; } = new(3584, TimeSpan.FromHours(24));

    public TimeSpan EffectiveExpirationTtl => ExpirationTtl ?? TimeSpan.FromHours(24);
}

public sealed record NotificationProtocolSourceV1(
    [property: JsonPropertyName("appId")] string? AppId,
    [property: JsonPropertyName("displayName")] string DisplayName);

public sealed record NotificationProtocolContentV1(
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("body")] string? Body);

public sealed record NotificationProtocolTimestampsV1(
    [property: JsonPropertyName("createdUtc")] DateTimeOffset CreatedUtc,
    [property: JsonPropertyName("capturedUtc")] DateTimeOffset CapturedUtc,
    [property: JsonPropertyName("expiresUtc")] DateTimeOffset ExpiresUtc);

public sealed record NotificationProtocolDeliveryV1(
    [property: JsonPropertyName("origin")] string Origin,
    [property: JsonPropertyName("sourceDeviceId")] string SourceDeviceId);

/// <summary>
/// Transport-independent, versioned JSON notification payload (Protocol v1).
/// </summary>
public sealed record NotificationProtocolMessageV1(
    [property: JsonPropertyName("protocolVersion")] string ProtocolVersion,
    [property: JsonPropertyName("messageId")] string MessageId,
    [property: JsonPropertyName("notificationId")] string NotificationId,
    [property: JsonPropertyName("source")] NotificationProtocolSourceV1 Source,
    [property: JsonPropertyName("content")] NotificationProtocolContentV1 Content,
    [property: JsonPropertyName("timestamps")] NotificationProtocolTimestampsV1 Timestamps,
    [property: JsonPropertyName("delivery")] NotificationProtocolDeliveryV1 Delivery);

/// <summary>
/// Outcome of serializing and byte-validating a NotificationProtocolMessageV1.
/// Error messages never include notification title or body text.
/// </summary>
public sealed record NotificationSerializationResult(
    bool Success,
    NotificationProtocolMessageV1? Message,
    string? Json,
    byte[]? Utf8Bytes,
    int ByteCount,
    bool WasTruncated,
    string? ErrorMessage);

/// <summary>
/// Deterministic, UTF-8 byte-aware serializer and validator for Synora Notification Protocol v1.
/// </summary>
public static class NotificationProtocolV1Serializer
{
    public const string SupportedVersion = "1";
    private const string Ellipsis = "…";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static NotificationSerializationResult Serialize(
        CapturedNotification? notification,
        string? sourceDeviceId,
        NotificationPayloadSizePolicy? sizePolicy = null,
        string? messageId = null)
    {
        NotificationPayloadSizePolicy policy = sizePolicy ?? NotificationPayloadSizePolicy.Default;
        if (policy.MaxPayloadBytes <= 0)
        {
            return Fail("Payload size limit must be positive.");
        }

        if (notification is null)
        {
            return Fail("Captured notification was null.");
        }

        if (string.IsNullOrWhiteSpace(notification.NormalizedId))
        {
            return Fail("Notification is missing a valid NormalizedId.");
        }

        if (!notification.HasContent)
        {
            return Fail("Notification has no title or body content.");
        }

        if (string.IsNullOrWhiteSpace(sourceDeviceId))
        {
            return Fail("Source device identifier is required.");
        }

        string resolvedMessageId = string.IsNullOrWhiteSpace(messageId)
            ? Guid.NewGuid().ToString("D")
            : messageId.Trim();

        DateTimeOffset createdUtc = notification.EffectiveTimestampUtc.ToUniversalTime();
        DateTimeOffset capturedUtc = notification.CapturedAtUtc.ToUniversalTime();
        DateTimeOffset expiresUtc = capturedUtc.Add(policy.EffectiveExpirationTtl);

        var message = new NotificationProtocolMessageV1(
            ProtocolVersion: SupportedVersion,
            MessageId: resolvedMessageId,
            NotificationId: notification.NormalizedId.Trim(),
            Source: new NotificationProtocolSourceV1(
                AppId: string.IsNullOrWhiteSpace(notification.AppUserModelId) ? null : notification.AppUserModelId.Trim(),
                DisplayName: notification.DisplaySource),
            Content: new NotificationProtocolContentV1(
                Title: string.IsNullOrWhiteSpace(notification.Title) ? null : notification.Title.Trim(),
                Body: string.IsNullOrWhiteSpace(notification.Body) ? null : notification.Body.Trim()),
            Timestamps: new NotificationProtocolTimestampsV1(
                CreatedUtc: createdUtc,
                CapturedUtc: capturedUtc,
                ExpiresUtc: expiresUtc),
            Delivery: new NotificationProtocolDeliveryV1(
                Origin: notification.Origin == NotificationCaptureOrigin.LiveEvent ? "windows-live" : "windows-initial",
                SourceDeviceId: sourceDeviceId.Trim()));

        return SerializeWithBudget(message, policy.MaxPayloadBytes);
    }

    public static NotificationSerializationResult SerializeWithBudget(
        NotificationProtocolMessageV1 message,
        int maxPayloadBytes)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (maxPayloadBytes <= 0)
        {
            return Fail("Payload size limit must be positive.");
        }

        if (!string.Equals(message.ProtocolVersion, SupportedVersion, StringComparison.Ordinal))
        {
            return Fail($"Unsupported protocol version '{message.ProtocolVersion}'.");
        }

        string json = JsonSerializer.Serialize(message, JsonOptions);
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        if (bytes.Length <= maxPayloadBytes)
        {
            return new NotificationSerializationResult(true, message, json, bytes, bytes.Length, false, null);
        }

        // Measure the fixed overhead with empty title/body so we never strip protocol metadata.
        NotificationProtocolMessageV1 emptyContentMessage = message with
        {
            Content = new NotificationProtocolContentV1(null, null)
        };
        int overheadBytes = Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(emptyContentMessage, JsonOptions));
        if (overheadBytes > maxPayloadBytes)
        {
            return Fail($"Protocol metadata overhead ({overheadBytes} bytes) exceeds configured limit ({maxPayloadBytes} bytes).");
        }

        // Controlled truncation: shrink Body first, then Title if still over budget.
        string? currentTitle = message.Content.Title;
        string? currentBody = message.Content.Body;

        if (!string.IsNullOrEmpty(currentBody))
        {
            currentBody = ShrinkToFit(
                currentBody,
                candidate =>
                {
                    var probe = message with { Content = new NotificationProtocolContentV1(currentTitle, candidate) };
                    return Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(probe, JsonOptions)) <= maxPayloadBytes;
                });
        }

        NotificationProtocolMessageV1 afterBody = message with
        {
            Content = new NotificationProtocolContentV1(currentTitle, currentBody)
        };
        if (Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(afterBody, JsonOptions)) > maxPayloadBytes
            && !string.IsNullOrEmpty(currentTitle))
        {
            currentTitle = ShrinkToFit(
                currentTitle,
                candidate =>
                {
                    var probe = message with { Content = new NotificationProtocolContentV1(candidate, currentBody) };
                    return Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(probe, JsonOptions)) <= maxPayloadBytes;
                });
        }

        NotificationProtocolMessageV1 truncated = message with
        {
            Content = new NotificationProtocolContentV1(currentTitle, currentBody)
        };
        string finalJson = JsonSerializer.Serialize(truncated, JsonOptions);
        byte[] finalBytes = Encoding.UTF8.GetBytes(finalJson);

        if (finalBytes.Length > maxPayloadBytes)
        {
            return Fail($"Serialized notification ({finalBytes.Length} bytes) could not fit within {maxPayloadBytes}-byte limit.");
        }

        return new NotificationSerializationResult(true, truncated, finalJson, finalBytes, finalBytes.Length, true, null);
    }

    public static bool TryDeserialize(
        string? json,
        out NotificationProtocolMessageV1? message,
        out string? validationError)
    {
        message = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            validationError = "Protocol payload JSON was empty.";
            return false;
        }

        try
        {
            NotificationProtocolMessageV1? parsed = JsonSerializer.Deserialize<NotificationProtocolMessageV1>(json, JsonOptions);
            if (parsed is null)
            {
                validationError = "Protocol payload deserialized to null.";
                return false;
            }

            if (!string.Equals(parsed.ProtocolVersion, SupportedVersion, StringComparison.Ordinal))
            {
                validationError = $"Unsupported protocol version '{parsed.ProtocolVersion}'.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(parsed.MessageId)
                || string.IsNullOrWhiteSpace(parsed.NotificationId)
                || parsed.Source is null
                || parsed.Content is null
                || parsed.Timestamps is null
                || parsed.Delivery is null)
            {
                validationError = "Protocol payload is missing required fields.";
                return false;
            }

            message = parsed;
            validationError = null;
            return true;
        }
        catch (JsonException)
        {
            validationError = "Protocol payload contained malformed JSON.";
            return false;
        }
    }

    private static string? ShrinkToFit(string original, Func<string?, bool> fits)
    {
        if (fits(original))
        {
            return original;
        }

        // Binary search on Unicode scalar (Rune) indices so surrogate pairs / emoji are never split.
        var runeEndOffsets = new List<int> { 0 };
        foreach (Rune rune in original.EnumerateRunes())
        {
            runeEndOffsets.Add(runeEndOffsets[^1] + rune.Utf16SequenceLength);
        }

        int low = 0;
        int high = runeEndOffsets.Count - 1;
        string? best = null;

        while (low <= high)
        {
            int mid = low + ((high - low) / 2);
            string candidate = mid == 0
                ? Ellipsis
                : string.Concat(original.AsSpan(0, runeEndOffsets[mid]), Ellipsis);

            if (fits(candidate))
            {
                best = candidate;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        if (best is not null)
        {
            return best;
        }

        return fits(string.Empty) ? string.Empty : null;
    }

    private static NotificationSerializationResult Fail(string error) =>
        new(false, null, null, null, 0, false, error);
}
