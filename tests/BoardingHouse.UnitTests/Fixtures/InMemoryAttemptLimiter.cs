using BoardingHouse.Application.Services.Throttling;

namespace BoardingHouse.UnitTests.Fixtures;

// Same rules as RedisAttemptLimiter (tested against Redis in the integration tests), for unit tests of its callers
internal sealed class InMemoryAttemptLimiter : IAttemptLimiter
{
    private readonly Dictionary<string, (int Count, DateTimeOffset ExpiresAt)> _counters = [];
    private readonly Dictionary<string, HashSet<string>> _groups = [];

    public Task<AttemptResult> TryAcquireAsync(IReadOnlyList<AttemptLimit> limits, CancellationToken cancellationToken = default)
    {
        lock (_counters)
        {
            var now = DateTimeOffset.UtcNow;
            var full = limits
                .Select(l => (Limit: l, Counter: Current(l.Key, now)))
                .Where(x => x.Counter is { } c && c.Count >= x.Limit.Limit)
                .Select(x => x.Counter!.Value.ExpiresAt - now)
                .ToList();
            if (full.Count > 0)
            {
                return Task.FromResult(AttemptResult.Reject(full.Max()));
            }

            foreach (var limit in limits)
            {
                var counter = Current(limit.Key, now) ?? (0, now + limit.Window);
                _counters[limit.Key] = (counter.Count + 1, counter.ExpiresAt);
                if (limit.Group is { } group)
                {
                    (_groups.TryGetValue(group, out var keys) ? keys : _groups[group] = []).Add(limit.Key);
                }
            }

            return Task.FromResult(AttemptResult.Allow);
        }
    }

    public Task ReleaseAsync(string key, CancellationToken cancellationToken = default)
    {
        lock (_counters)
        {
            if (Current(key, DateTimeOffset.UtcNow) is { } counter)
            {
                if (counter.Count <= 1)
                {
                    _counters.Remove(key);
                }
                else
                {
                    _counters[key] = (counter.Count - 1, counter.ExpiresAt);
                }
            }
        }

        return Task.CompletedTask;
    }

    public Task ResetAsync(string key, CancellationToken cancellationToken = default)
    {
        lock (_counters)
        {
            _counters.Remove(key);
        }

        return Task.CompletedTask;
    }

    public Task ResetGroupAsync(string group, CancellationToken cancellationToken = default)
    {
        lock (_counters)
        {
            if (_groups.Remove(group, out var keys))
            {
                foreach (var key in keys)
                {
                    _counters.Remove(key);
                }
            }
        }

        return Task.CompletedTask;
    }

    private (int Count, DateTimeOffset ExpiresAt)? Current(string key, DateTimeOffset now) =>
        _counters.TryGetValue(key, out var counter) && counter.ExpiresAt > now ? counter : null;
}
