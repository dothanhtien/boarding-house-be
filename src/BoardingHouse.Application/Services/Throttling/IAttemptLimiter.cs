namespace BoardingHouse.Application.Services.Throttling;

/// <summary>
/// Fixed-window attempt counter shared across instances (Redis-backed). Use it to cap actions whose
/// outcome leaks information, e.g. probing whether a value is already taken by someone else.
/// </summary>
public interface IAttemptLimiter
{
    /// <summary>
    /// Records one attempt under <paramref name="key"/>. Not allowed, without recording, when
    /// <paramref name="limit"/> attempts were already made in the current window; <c>RetryAfter</c> is then what is
    /// left of that window.
    /// </summary>
    Task<AttemptResult> TryAcquireAsync(string key, int limit, TimeSpan window, CancellationToken cancellationToken = default);
}
