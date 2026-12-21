using System.Net;

namespace EdgeBar.Core;

public sealed class RateLimitedException(TimeSpan? delta, DateTimeOffset? date) : HttpRequestException("The request was rate limited.", null, HttpStatusCode.TooManyRequests)
{
    public static RateLimitedException From(HttpResponseMessage response) => new(response.Headers.RetryAfter?.Delta, response.Headers.RetryAfter?.Date);
    public static RateLimitedException Held(DateTimeOffset retryAt) => new(null, null) { RetryAt = retryAt, Sent = false };

    public bool Sent { get; private init; } = true;
    public DateTimeOffset? RetryAt { get; set; }
    public TimeSpan? RetryAfter(DateTimeOffset now) => delta ?? (date is { } at ? at - now : null);
}

// and ends with the first answer that is not one; only this growth has an upper limit. A Retry-After is the server's own time
public sealed class RateLimitBackoff
{
    public static readonly TimeSpan MinDelay = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan MaxGrowth = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MaxPlausibleRetryAfter = TimeSpan.FromDays(7);
    public const double JitterShare = 0.1;
    private const int MaxFailures = 16;
    private TimeSpan _wait;

    public int Failures { get; private set; }
    public DateTimeOffset? Until { get; private set; }

    public static TimeSpan Delay(int failures, TimeSpan? retryAfter, double jitter)
    {
        var grown = failures <= 1 ? FirstDelay : TimeSpan.FromTicks((long)Math.Min(FirstDelay.Ticks * Math.Pow(2, Math.Min(failures, MaxFailures) - 1), MaxGrowth.Ticks));
        var delay = grown;
        if (retryAfter is { } told && told <= MaxPlausibleRetryAfter)
        {
            delay = told < MinDelay ? MinDelay : told;
            if (failures > 1 && grown > delay) delay = grown;
        }
        return delay + delay * (JitterShare * Math.Clamp(double.IsNaN(jitter) ? 0 : jitter, 0, 1));
    }

    public DateTimeOffset? RetryAt(DateTimeOffset now)
    {
        if (Until is not { } until) return null;
        if (until - now > _wait) Until = until = now + _wait;
        return until > now ? until : null;
    }

    public DateTimeOffset Fail(DateTimeOffset now, TimeSpan? retryAfter, double jitter)
    {
        Failures = Math.Min(Failures + 1, MaxFailures);
        _wait = Delay(Failures, retryAfter, jitter);
        return (Until = now + _wait).Value;
    }

    public void Reset() { Failures = 0; Until = null; _wait = default; }
}
