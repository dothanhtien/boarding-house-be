using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using BoardingHouse.Application.Services.Throttling;

namespace BoardingHouse.Infrastructure.Services.Throttling;

public class DistributedAttemptLimiter(IDistributedCache cache, ILogger<DistributedAttemptLimiter> logger) : IAttemptLimiter
{
    private sealed record Window(int Count, DateTimeOffset ExpiresAt);

    // Redis rounds a TTL down to whole seconds: without slack a short window's entry could vanish before the window ends.
    // ExpiresAt, not the TTL, decides when the window is over.
    private static readonly TimeSpan ExpirySlack = TimeSpan.FromSeconds(1);

    public async Task<AttemptResult> TryAcquireAsync(string key, int limit, TimeSpan window, CancellationToken cancellationToken = default)
    {
        var cacheKey = $"attempts:{key}";
        try
        {
            var json = await cache.GetStringAsync(cacheKey, cancellationToken);
            var current = json is null ? null : JsonSerializer.Deserialize<Window>(json);
            var now = DateTimeOffset.UtcNow;

            if (current is null || current.ExpiresAt <= now)
            {
                current = new Window(0, now.Add(window));
            }

            if (current.Count >= limit)
            {
                return AttemptResult.Reject(current.ExpiresAt - now);
            }

            await cache.SetStringAsync(
                cacheKey,
                JsonSerializer.Serialize(current with { Count = current.Count + 1 }),
                new DistributedCacheEntryOptions { AbsoluteExpiration = current.ExpiresAt + ExpirySlack },
                cancellationToken);
            return AttemptResult.Allow;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to check attempt limit for {Key}; allowing the attempt", cacheKey);
            return AttemptResult.Allow;
        }
    }
}
