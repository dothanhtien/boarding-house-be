using StackExchange.Redis;
using BoardingHouse.Application.Services.Throttling;

namespace BoardingHouse.Infrastructure.Services.Throttling;

public class RedisAttemptLimiter(IConnectionMultiplexer redis, ILogger<RedisAttemptLimiter> logger) : IAttemptLimiter
{
    // One script, so parallel attempts cannot all read a count under the limit. Returns -1 when allowed, otherwise
    // the ms left of the longest full window. KEYS: the counters, then their group sets; ARGV, per counter: limit,
    // window in ms, index of its group in KEYS (0: none)
    private const string AcquireScript = """
        local counters = #ARGV / 3
        local retryAfter = -1
        for i = 1, counters do
          local count = tonumber(redis.call('GET', KEYS[i]) or '0')
          if count >= tonumber(ARGV[3 * i - 2]) then
            retryAfter = math.max(retryAfter, redis.call('PTTL', KEYS[i]), 0)
          end
        end
        if retryAfter >= 0 then
          return retryAfter
        end
        for i = 1, counters do
          local key, window, group = KEYS[i], tonumber(ARGV[3 * i - 1]), tonumber(ARGV[3 * i])
          if redis.call('INCR', key) == 1 then
            redis.call('PEXPIRE', key, window)
          end
          if group > 0 then
            redis.call('SADD', KEYS[group], key)
            if redis.call('PTTL', KEYS[group]) < window then
              redis.call('PEXPIRE', KEYS[group], window)
            end
          end
        end
        return -1
        """;

    // DECR on a missing key would create a counter without an expiry
    private const string ReleaseScript = """
        if redis.call('EXISTS', KEYS[1]) == 1 and redis.call('DECR', KEYS[1]) <= 0 then
          redis.call('DEL', KEYS[1])
        end
        return 0
        """;

    // The counters are named by the set, not passed as KEYS: fine on one Redis node, not on a cluster
    private const string ResetGroupScript = """
        for _, key in ipairs(redis.call('SMEMBERS', KEYS[1])) do
          redis.call('DEL', key)
        end
        redis.call('DEL', KEYS[1])
        return 0
        """;

    public async Task<AttemptResult> TryAcquireAsync(IReadOnlyList<AttemptLimit> limits, CancellationToken cancellationToken = default)
    {
        try
        {
            var groups = limits.Select(l => l.Group).OfType<string>().Distinct().ToList();
            var keys = limits.Select(l => (RedisKey)CacheKey(l.Key))
                .Concat(groups.Select(g => (RedisKey)GroupKey(g)))
                .ToArray();
            var args = limits
                .SelectMany(l => new RedisValue[]
                {
                    l.Limit,
                    (long)Math.Ceiling(l.Window.TotalMilliseconds),
                    l.Group is null ? 0 : limits.Count + groups.IndexOf(l.Group) + 1
                })
                .ToArray();

            var retryAfter = (long)await redis.GetDatabase().ScriptEvaluateAsync(AcquireScript, keys, args);
            return retryAfter < 0 ? AttemptResult.Allow : AttemptResult.Reject(TimeSpan.FromMilliseconds(retryAfter));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to check attempt limits for {Keys}; allowing the attempt",
                string.Join(", ", limits.Select(l => CacheKey(l.Key))));
            return AttemptResult.Allow;
        }
    }

    public async Task ReleaseAsync(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            await redis.GetDatabase().ScriptEvaluateAsync(ReleaseScript, [CacheKey(key)]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to release an attempt of {Key}", CacheKey(key));
        }
    }

    public async Task ResetAsync(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            await redis.GetDatabase().KeyDeleteAsync(CacheKey(key));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to reset the attempts of {Key}", CacheKey(key));
        }
    }

    public async Task ResetGroupAsync(string group, CancellationToken cancellationToken = default)
    {
        try
        {
            await redis.GetDatabase().ScriptEvaluateAsync(ResetGroupScript, [GroupKey(group)]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to reset the attempts of group {Group}", GroupKey(group));
        }
    }

    private static string CacheKey(string key) => $"attempts:{key}";

    private static string GroupKey(string group) => $"attempt-groups:{group}";
}
