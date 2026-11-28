using System.Net;
using System.Net.Http.Headers;

namespace Synora.Services;

/// <summary>
/// Explicit failure classification for outbound ntfy delivery attempts.
/// </summary>
public enum NtfyFailureKind
{
    None = 0,
    Retryable = 1,
    Permanent = 2,
    Canceled = 3
}

/// <summary>
/// Conservative, bounded exponential-backoff retry policy for transient ntfy HTTP delivery failures.
/// Configurable internally for deterministic automated testing without exposing unnecessary UI knobs.
/// </summary>
public sealed class NtfyRetryPolicy
{
    public static NtfyRetryPolicy Default { get; } = new(
        maxAttempts: 5,
        initialRetryDelay: TimeSpan.FromSeconds(1),
        maxRetryDelay: TimeSpan.FromSeconds(30),
        maxJitter: TimeSpan.FromMilliseconds(250));

    public int MaxAttempts { get; }
    public TimeSpan InitialRetryDelay { get; }
    public TimeSpan MaxRetryDelay { get; }
    public TimeSpan MaxJitter { get; }

    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly Func<double> _jitterFractionProvider;

    public NtfyRetryPolicy(
        int maxAttempts = 3,
        TimeSpan? initialRetryDelay = null,
        TimeSpan? maxRetryDelay = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        Func<DateTimeOffset>? utcNowProvider = null,
        TimeSpan? maxJitter = null,
        Func<double>? jitterFractionProvider = null)
    {
        if (maxAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), "MaxAttempts must be at least 1.");
        }

        MaxAttempts = maxAttempts;
        InitialRetryDelay = initialRetryDelay ?? TimeSpan.FromSeconds(1);
        MaxRetryDelay = maxRetryDelay ?? TimeSpan.FromSeconds(15);
        MaxJitter = maxJitter ?? TimeSpan.Zero;

        if (InitialRetryDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(initialRetryDelay));
        }

        if (MaxRetryDelay < InitialRetryDelay)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRetryDelay));
        }

        if (MaxJitter < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxJitter));
        }

        _delayAsync = delayAsync ?? Task.Delay;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _jitterFractionProvider = jitterFractionProvider ?? (() => Random.Shared.NextDouble());
    }

    public DateTimeOffset GetUtcNow() => _utcNowProvider();

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        _delayAsync(delay, cancellationToken);

    /// <summary>
    /// Classifies an HTTP status code into Retryable or Permanent.
    /// Retryable: 408, 429, 500, 502, 503, 504 (and other transient 5xx excluding 501/505).
    /// Permanent: 3xx redirects, 400, 401, 403, 404, and all other 4xx client errors.
    /// </summary>
    public static NtfyFailureKind ClassifyHttpStatus(int statusCode)
    {
        if (statusCode is >= 200 and < 300)
        {
            return NtfyFailureKind.None;
        }

        if (statusCode is (int)HttpStatusCode.RequestTimeout or (int)HttpStatusCode.TooManyRequests)
        {
            return NtfyFailureKind.Retryable;
        }

        if (statusCode is (int)HttpStatusCode.NotImplemented or (int)HttpStatusCode.HttpVersionNotSupported)
        {
            return NtfyFailureKind.Permanent;
        }

        if (statusCode is >= 500 and <= 599)
        {
            return NtfyFailureKind.Retryable;
        }

        return NtfyFailureKind.Permanent;
    }

    /// <summary>
    /// Computes the bounded delay before the next retry attempt (failedAttemptNumber is 1-based: 1 -> 1s, 2 -> 2s).
    /// Respects Retry-After when positive, always clamped to MaxRetryDelay.
    /// </summary>
    public TimeSpan ComputeRetryDelay(int failedAttemptNumber, TimeSpan? retryAfterHeaderDelay = null)
    {
        int exponent = Math.Max(0, failedAttemptNumber - 1);
        double multiplier = Math.Pow(2, exponent);
        double backoffMs = InitialRetryDelay.TotalMilliseconds * multiplier;
        TimeSpan baseDelay = TimeSpan.FromMilliseconds(Math.Min(backoffMs, MaxRetryDelay.TotalMilliseconds));

        if (retryAfterHeaderDelay is { } serverDelay && serverDelay > TimeSpan.Zero)
        {
            baseDelay = serverDelay > baseDelay ? serverDelay : baseDelay;
        }

        if (MaxJitter > TimeSpan.Zero)
        {
            double fraction = Math.Clamp(_jitterFractionProvider(), 0.0, 1.0);
            baseDelay += TimeSpan.FromMilliseconds(MaxJitter.TotalMilliseconds * fraction);
        }

        return baseDelay <= MaxRetryDelay ? baseDelay : MaxRetryDelay;
    }

    /// <summary>
    /// Safely parses an HTTP Retry-After header (delta-seconds or HTTP-date) without throwing.
    /// </summary>
    public TimeSpan? ParseRetryAfter(RetryConditionHeaderValue? retryAfter)
    {
        if (retryAfter is null)
        {
            return null;
        }

        if (retryAfter.Delta is { } delta)
        {
            if (delta <= TimeSpan.Zero)
            {
                return null;
            }

            return delta <= MaxRetryDelay ? delta : MaxRetryDelay;
        }

        if (retryAfter.Date is { } targetDate)
        {
            TimeSpan remaining = targetDate - _utcNowProvider();
            if (remaining <= TimeSpan.Zero)
            {
                return null;
            }

            return remaining <= MaxRetryDelay ? remaining : MaxRetryDelay;
        }

        return null;
    }
}
