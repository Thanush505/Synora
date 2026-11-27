using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Synora.Relay.Models;

namespace Synora.Relay.Delivery;

public sealed record ApnsPayloadMapResult(
    bool Success,
    string? JsonPayload,
    int ByteCount,
    bool WasTruncated,
    string? ErrorMessage);

/// <summary>
/// Maps Synora Protocol v1 notifications into Apple APNs alert JSON payloads,
/// enforcing Apple's 4,096-byte UTF-8 total payload limit with Rune-safe truncation.
/// </summary>
public static class ApnsPayloadMapper
{
    public const int ApnsMaxPayloadBytes = 4096;
    private const string Ellipsis = "…";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static ApnsPayloadMapResult Map(
        NotificationProtocolV1Dto notification,
        int maxPayloadBytes = ApnsMaxPayloadBytes)
    {
        ArgumentNullException.ThrowIfNull(notification);

        if (maxPayloadBytes <= 0 || maxPayloadBytes > ApnsMaxPayloadBytes)
        {
            return new ApnsPayloadMapResult(false, null, 0, false, $"Invalid APNs payload budget ({maxPayloadBytes}).");
        }

        string sourceApp = string.IsNullOrWhiteSpace(notification.Source?.DisplayName)
            ? "Windows"
            : notification.Source.DisplayName.Trim();

        string? rawTitle = string.IsNullOrWhiteSpace(notification.Content?.Title)
            ? null
            : notification.Content.Title.Trim();

        string? rawBody = string.IsNullOrWhiteSpace(notification.Content?.Body)
            ? null
            : notification.Content.Body.Trim();

        string alertTitle = rawTitle is not null ? $"{sourceApp}: {rawTitle}" : sourceApp;
        string alertBody = rawBody ?? "(Notification)";

        if (notification.Timestamps is null)
        {
            return new ApnsPayloadMapResult(false, null, 0, false, "Notification timestamps are required.");
        }

        var synoraMeta = new SynoraApnsMeta(
            Version: notification.ProtocolVersion ?? "1",
            MessageId: notification.MessageId ?? string.Empty,
            NotificationId: notification.NotificationId ?? string.Empty,
            AppId: notification.Source?.AppId,
            AppName: sourceApp,
            CreatedUtc: notification.Timestamps.CreatedUtc,
            CapturedUtc: notification.Timestamps.CapturedUtc,
            ExpiresUtc: notification.Timestamps.ExpiresUtc);

        string initialJson = SerializeEnvelope(alertTitle, alertBody, synoraMeta);
        int initialBytes = Encoding.UTF8.GetByteCount(initialJson);
        if (initialBytes <= maxPayloadBytes)
        {
            return new ApnsPayloadMapResult(true, initialJson, initialBytes, WasTruncated: false, null);
        }

        // Verify fixed envelope + metadata fits before truncating alert text.
        int overhead = Encoding.UTF8.GetByteCount(SerializeEnvelope(string.Empty, string.Empty, synoraMeta));
        if (overhead > maxPayloadBytes)
        {
            return new ApnsPayloadMapResult(false, null, overhead, false, $"APNs metadata overhead ({overhead} bytes) exceeds {maxPayloadBytes}-byte limit.");
        }

        string truncatedBody = ShrinkToFit(
            alertBody,
            candidate => Encoding.UTF8.GetByteCount(SerializeEnvelope(alertTitle, candidate, synoraMeta)) <= maxPayloadBytes);

        string truncatedTitle = alertTitle;
        if (Encoding.UTF8.GetByteCount(SerializeEnvelope(truncatedTitle, truncatedBody, synoraMeta)) > maxPayloadBytes)
        {
            truncatedTitle = ShrinkToFit(
                alertTitle,
                candidate => Encoding.UTF8.GetByteCount(SerializeEnvelope(candidate, truncatedBody, synoraMeta)) <= maxPayloadBytes);
        }

        string finalJson = SerializeEnvelope(truncatedTitle, truncatedBody, synoraMeta);
        int finalBytes = Encoding.UTF8.GetByteCount(finalJson);
        if (finalBytes > maxPayloadBytes)
        {
            return new ApnsPayloadMapResult(false, null, finalBytes, true, $"APNs payload ({finalBytes} bytes) exceeds {maxPayloadBytes}-byte limit.");
        }

        return new ApnsPayloadMapResult(true, finalJson, finalBytes, WasTruncated: true, null);
    }

    private static string SerializeEnvelope(string title, string body, SynoraApnsMeta meta)
    {
        var envelope = new ApnsEnvelope(
            Aps: new ApsSection(
                Alert: new ApsAlert(title, body),
                Sound: "default"),
            Synora: meta);

        return JsonSerializer.Serialize(envelope, JsonOptions);
    }

    private static string ShrinkToFit(string original, Func<string, bool> fits)
    {
        if (fits(original))
        {
            return original;
        }

        var runeEnds = new List<int> { 0 };
        foreach (Rune rune in original.EnumerateRunes())
        {
            runeEnds.Add(runeEnds[^1] + rune.Utf16SequenceLength);
        }

        int low = 0;
        int high = runeEnds.Count - 1;
        string? best = null;

        while (low <= high)
        {
            int mid = low + ((high - low) / 2);
            string candidate = mid == 0
                ? Ellipsis
                : string.Concat(original.AsSpan(0, runeEnds[mid]), Ellipsis);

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

        return best ?? string.Empty;
    }

    private sealed record ApnsEnvelope(
        [property: JsonPropertyName("aps")] ApsSection Aps,
        [property: JsonPropertyName("synora")] SynoraApnsMeta Synora);

    private sealed record ApsSection(
        [property: JsonPropertyName("alert")] ApsAlert Alert,
        [property: JsonPropertyName("sound")] string Sound);

    private sealed record ApsAlert(
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("body")] string Body);

    private sealed record SynoraApnsMeta(
        [property: JsonPropertyName("v")] string Version,
        [property: JsonPropertyName("mid")] string MessageId,
        [property: JsonPropertyName("nid")] string NotificationId,
        [property: JsonPropertyName("appId")] string? AppId,
        [property: JsonPropertyName("app")] string AppName,
        [property: JsonPropertyName("createdUtc")] DateTimeOffset CreatedUtc,
        [property: JsonPropertyName("capturedUtc")] DateTimeOffset CapturedUtc,
        [property: JsonPropertyName("expiresUtc")] DateTimeOffset ExpiresUtc);
}
