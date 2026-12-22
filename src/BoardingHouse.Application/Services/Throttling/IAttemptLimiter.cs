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

    /// <summary>
    /// Not allowed when <paramref name="limit"/> attempts were already recorded under <paramref name="key"/> in the
    /// current window. Records nothing: pair it with <see cref="RecordAsync"/> to count only some outcomes.
    /// </summary>
    Task<AttemptResult> CheckAsync(string key, int limit, CancellationToken cancellationToken = default);

    /// <summary>Records one attempt, opening a window of <paramref name="window"/> when none is open.</summary>
    Task RecordAsync(string key, TimeSpan window, CancellationToken cancellationToken = default);

    /// <summary>Forgets the attempts recorded under <paramref name="key"/>.</summary>
    Task ResetAsync(string key, CancellationToken cancellationToken = default);
}
