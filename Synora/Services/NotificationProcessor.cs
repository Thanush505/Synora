using System.Security.Cryptography;
using System.Text;
using Synora.Models;

namespace Synora.Services;

/// <summary>
/// Outcome of running a raw Windows notification through Synora's centralized processing pipeline.
/// </summary>
public enum NotificationProcessingOutcome
{
    Accepted,
    Excluded,
    Invalid,
    Error
}

/// <summary>
/// Result of processing and normalizing a raw notification.
/// </summary>
public sealed record NotificationProcessingResult(
    NotificationProcessingOutcome Outcome,
    CapturedNotification? Notification,
    string? Reason);

/// <summary>
/// Centralized source-exclusion, normalization, validation, and identifier builder for captured notifications.
/// </summary>
public sealed class NotificationProcessor
{
    private const int MinValidYear = 2000;
    private const int MaxValidYear = 2100;

    /// <summary>
    /// Executes the centralized processing pipeline on raw notification metadata:
    /// source normalization -> exclusion -> content &amp; UTC timestamp normalization -> validation -> identifier generation.
    /// </summary>
    public NotificationProcessingResult Process(RawNotificationData? raw)
    {
        if (raw is null)
        {
            return new NotificationProcessingResult(
                NotificationProcessingOutcome.Invalid,
                null,
                "Raw notification data was null.");
        }

        try
        {
            string? appUserModelId = NormalizeOptionalText(raw.AppUserModelId);
            string? appDisplayName = NormalizeOptionalText(raw.AppDisplayName);

            // Enforce source exclusions (such as Phone Link) before normalizing into accepted notifications.
            if (NotificationExclusionPolicy.IsExcludedSource(appUserModelId, appDisplayName))
            {
                return new NotificationProcessingResult(
                    NotificationProcessingOutcome.Excluded,
                    null,
                    "Notification originated from an excluded source.");
            }

            (string? title, string? body) = NormalizeTextElements(raw.TextElements);

            DateTimeOffset capturedAtUtc = raw.CapturedAtUtc == default
                ? DateTimeOffset.UtcNow
                : raw.CapturedAtUtc.ToUniversalTime();

            DateTimeOffset? notificationTimestampUtc = NormalizeCreationTimestampUtc(raw.RawCreationTime);

            if (raw.NotificationId == 0
                && appUserModelId is null
                && appDisplayName is null
                && title is null
                && body is null)
            {
                return new NotificationProcessingResult(
                    NotificationProcessingOutcome.Invalid,
                    null,
                    "Notification contained no identifiable metadata or content.");
            }

            string normalizedId = raw.NotificationId != 0
                ? $"win:{raw.NotificationId}"
                : $"win-fallback:{ComputeFallbackHash(appUserModelId, appDisplayName, notificationTimestampUtc, title, body)}";

            var normalized = new CapturedNotification(
                NotificationId: raw.NotificationId,
                NormalizedId: normalizedId,
                DeduplicationKey: normalizedId,
                AppUserModelId: appUserModelId,
                AppDisplayName: appDisplayName,
                Title: title,
                Body: body,
                NotificationTimestampUtc: notificationTimestampUtc,
                CapturedAtUtc: capturedAtUtc,
                Origin: raw.Origin);

            return new NotificationProcessingResult(
                NotificationProcessingOutcome.Accepted,
                normalized,
                null);
        }
        catch (Exception ex)
        {
            return new NotificationProcessingResult(
                NotificationProcessingOutcome.Error,
                null,
                $"Processing failed ({ex.GetType().Name}).");
        }
    }

    private static (string? Title, string? Body) NormalizeTextElements(IReadOnlyList<string?>? textElements)
    {
        if (textElements is null || textElements.Count == 0)
        {
            return (null, null);
        }

        // Preserve positional semantics: element 0 is toast title, subsequent non-empty elements form the body.
        string? title = NormalizeOptionalText(textElements[0]);

        List<string>? bodyLines = null;
        for (int i = 1; i < textElements.Count; i++)
        {
            string? line = NormalizeOptionalText(textElements[i]);
            if (line is not null)
            {
                bodyLines ??= [];
                bodyLines.Add(line);
            }
        }

        string? body = bodyLines is { Count: > 0 }
            ? string.Join("\n", bodyLines)
            : null;

        return (title, body);
    }

    private static string? NormalizeOptionalText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string normalizedLineEndings = value.Replace("\r\n", "\n", StringComparison.Ordinal)
                                          .Replace('\r', '\n')
                                          .Trim();

        return normalizedLineEndings.Length == 0 ? null : normalizedLineEndings;
    }

    private static DateTimeOffset? NormalizeCreationTimestampUtc(DateTimeOffset? rawCreationTime)
    {
        if (rawCreationTime is not { } ts || ts == default)
        {
            return null;
        }

        DateTimeOffset utc = ts.ToUniversalTime();
        if (utc.Year < MinValidYear || utc.Year > MaxValidYear)
        {
            return null;
        }

        return utc;
    }

    private static string ComputeFallbackHash(
        string? appUserModelId,
        string? appDisplayName,
        DateTimeOffset? notificationTimestampUtc,
        string? title,
        string? body)
    {
        string payload = string.Join(
            "\u001f",
            appUserModelId ?? string.Empty,
            appDisplayName ?? string.Empty,
            notificationTimestampUtc?.UtcTicks.ToString() ?? "0",
            title ?? string.Empty,
            body ?? string.Empty);

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexStringLower(hash[..8]);
    }
}
