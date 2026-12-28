namespace BoardingHouse.Application.Services.Throttling;

/// <summary>
/// Fixed-window counters, shared across instances and counted atomically. Fails open: Redis down allows every attempt.
/// </summary>
public interface IAttemptLimiter
{
    /// <summary>
    /// Records one attempt under every key, unless one of them already holds its limit in its current window: then
    /// records nothing and is not allowed, <c>RetryAfter</c> being what is left of the longest such window.
    /// </summary>
    Task<AttemptResult> TryAcquireAsync(IReadOnlyList<AttemptLimit> limits, CancellationToken cancellationToken = default);

    Task ReleaseAsync(string key, CancellationToken cancellationToken = default);

    Task ResetAsync(string key, CancellationToken cancellationToken = default);

    Task ResetGroupAsync(string group, CancellationToken cancellationToken = default);
}

/// <param name="Group">
/// Lets <see cref="IAttemptLimiter.ResetGroupAsync"/> forget keys it cannot name, e.g. one identifier from every IP.
/// </param>
public readonly record struct AttemptLimit(string Key, int Limit, TimeSpan Window, string? Group = null);

public static class AttemptLimiterExtensions
{
    public static Task<AttemptResult> TryAcquireAsync(
        this IAttemptLimiter attemptLimiter, string key, int limit, TimeSpan window, CancellationToken cancellationToken = default) =>
        attemptLimiter.TryAcquireAsync([new AttemptLimit(key, limit, window)], cancellationToken);
}
