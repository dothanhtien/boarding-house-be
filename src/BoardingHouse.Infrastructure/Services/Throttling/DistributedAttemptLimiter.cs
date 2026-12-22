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
        try
        {
            var now = DateTimeOffset.UtcNow;
            var current = await ReadAsync(key, now, cancellationToken) ?? new Window(0, now.Add(window));

            if (current.Count >= limit)
            {
                return AttemptResult.Reject(current.ExpiresAt - now);
            }

            await WriteAsync(key, current with { Count = current.Count + 1 }, cancellationToken);
            return AttemptResult.Allow;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to check attempt limit for {Key}; allowing the attempt", CacheKey(key));
            return AttemptResult.Allow;
        }
    }

    public async Task<AttemptResult> CheckAsync(string key, int limit, CancellationToken cancellationToken = default)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            return await ReadAsync(key, now, cancellationToken) is { } current && current.Count >= limit
                ? AttemptResult.Reject(current.ExpiresAt - now)
                : AttemptResult.Allow;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to check attempt limit for {Key}; allowing the attempt", CacheKey(key));
            return AttemptResult.Allow;
        }
    }

    public async Task RecordAsync(string key, TimeSpan window, CancellationToken cancellationToken = default)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            var current = await ReadAsync(key, now, cancellationToken) ?? new Window(0, now.Add(window));
            await WriteAsync(key, current with { Count = current.Count + 1 }, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to record an attempt for {Key}", CacheKey(key));
        }
    }

    public async Task ResetAsync(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            await cache.RemoveAsync(CacheKey(key), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to reset the attempts of {Key}", CacheKey(key));
        }
    }

    private static string CacheKey(string key) => $"attempts:{key}";

    private async Task<Window?> ReadAsync(string key, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var json = await cache.GetStringAsync(CacheKey(key), cancellationToken);
        var current = json is null ? null : JsonSerializer.Deserialize<Window>(json);
        return current is not null && current.ExpiresAt > now ? current : null;
    }

    private Task WriteAsync(string key, Window window, CancellationToken cancellationToken) =>
        cache.SetStringAsync(
            CacheKey(key),
            JsonSerializer.Serialize(window),
            new DistributedCacheEntryOptions { AbsoluteExpiration = window.ExpiresAt + ExpirySlack },
            cancellationToken);
}
