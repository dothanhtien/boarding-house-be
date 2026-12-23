using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using StackExchange.Redis;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Infrastructure.Services.Caching;

public class UserCache(IConnectionMultiplexer redis, IConfiguration configuration, ILogger<UserCache> logger) : IUserCache
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { MapUser } }
    };

    private static readonly HashSet<string> NotCached =
    [
        nameof(User.PasswordHash),
        nameof(User.RefreshTokens),
        nameof(User.UserRoles),
        nameof(User.OrganizationMembers)
    ];

    // Outlives any load in flight: its write must still see an invalidation made while it was loading
    private static readonly TimeSpan VersionLifetime = TimeSpan.FromDays(1);

    private const string SetIfUnchangedScript = """
        if (redis.call('GET', KEYS[2]) or '') == ARGV[1] then
          redis.call('SET', KEYS[1], ARGV[2], 'PX', ARGV[3])
        end
        return 0
        """;

    private const string InvalidateScript = """
        redis.call('INCR', KEYS[2])
        redis.call('PEXPIRE', KEYS[2], ARGV[1])
        redis.call('DEL', KEYS[1])
        return 0
        """;

    private static void MapUser(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Type != typeof(User))
        {
            return;
        }

        typeInfo.CreateObject = () => (User)Activator.CreateInstance(typeof(User), nonPublic: true)!;

        foreach (var property in typeInfo.Properties.Where(p => NotCached.Contains(p.Name)).ToList())
        {
            typeInfo.Properties.Remove(property);
        }

        foreach (var property in typeInfo.Properties.Where(p => p.Set is null))
        {
            if (property.AttributeProvider is PropertyInfo info && info.GetSetMethod(nonPublic: true) is { } setter)
            {
                property.Set = (target, value) => setter.Invoke(target, [value]);
            }
        }
    }

    private TimeSpan Ttl => TimeSpan.FromSeconds(configuration.GetValue("Redis:UserCacheTtlSeconds", 30));

    private IDatabase Database => redis.GetDatabase();

    public async Task<User?> GetOrLoadAsync(
        Guid userId, Func<CancellationToken, Task<User?>> load, CancellationToken cancellationToken = default)
    {
        RedisValue[] values;
        try
        {
            values = await Database.StringGetAsync([Key(userId), VersionKey(userId)]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to read cached user {UserId}; falling back to database", userId);
            return await load(cancellationToken);
        }

        if (!values[0].IsNull && await DeserializeAsync(userId, values[0]) is { } cached)
        {
            return cached;
        }

        var user = await load(cancellationToken);
        if (user is null)
        {
            return null;
        }

        try
        {
            await Database.ScriptEvaluateAsync(
                SetIfUnchangedScript,
                [Key(userId), VersionKey(userId)],
                [values[1].IsNull ? "" : values[1], Serialize(user), (long)Ttl.TotalMilliseconds]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to cache user {UserId}; continuing without caching", userId);
        }

        return user;
    }

    public async Task InvalidateAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        try
        {
            await Database.ScriptEvaluateAsync(
                InvalidateScript, [Key(userId), VersionKey(userId)], [(long)VersionLifetime.TotalMilliseconds]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to invalidate cached user {UserId}; stale entry may persist until TTL expiry", userId);
        }
    }

    private static string Serialize(User user) => JsonSerializer.Serialize(user, JsonOptions);

    private async Task<User?> DeserializeAsync(Guid userId, RedisValue json)
    {
        try
        {
            return JsonSerializer.Deserialize<User>(json.ToString(), JsonOptions);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Failed to deserialize cached user {UserId}; falling back to database", userId);
            await InvalidateAsync(userId);
            return null;
        }
    }

    private static string Key(Guid userId) => $"user:{userId}";

    private static string VersionKey(Guid userId) => $"user:{userId}:version";
}
