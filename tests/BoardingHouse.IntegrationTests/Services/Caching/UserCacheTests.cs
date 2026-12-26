using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Infrastructure.Services.Caching;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Services.Caching;

public class UserCacheTests : IAsyncLifetime
{
    private TestRedisDatabase _redis = null!;

    public async Task InitializeAsync() => _redis = await SharedTestInfrastructure.RentRedisDatabaseAsync();

    public Task DisposeAsync() => SharedTestInfrastructure.ReturnRedisDatabaseAsync(_redis);

    private IDatabase Database => _redis.Connection.GetDatabase();

    private UserCache CreateSut(IConnectionMultiplexer? redis = null, int? ttlSeconds = null)
    {
        var values = new Dictionary<string, string?>();
        if (ttlSeconds is not null)
        {
            values["Redis:UserCacheTtlSeconds"] = ttlSeconds.Value.ToString();
        }

        return new UserCache(
            redis ?? _redis.Connection,
            new ConfigurationBuilder().AddInMemoryCollection(values).Build(),
            NullLogger<UserCache>.Instance);
    }

    private static User NewUser() => TestEntities.New<User>(new
    {
        Id = Guid.NewGuid(),
        Email = "user@test.com",
        PasswordHash = "super-secret-hash",
        FullName = "Test User",
        IsActive = true,
        CreatedBy = SentinelActors.System
    });

    private static Task<User?> CacheAsync(UserCache sut, User user) =>
        sut.GetOrLoadAsync(user.Id, _ => Task.FromResult<User?>(user));

    private static Task<User?> CachedAsync(UserCache sut, Guid userId) =>
        sut.GetOrLoadAsync(userId, _ => Task.FromResult<User?>(null));

    [Fact]
    public async Task GetOrLoadAsync_CacheHit_RestoresThePrivateSetFields()
    {
        var user = NewUser();
        user.SetActive(false, DateTimeOffset.UtcNow);
        var sut = CreateSut();

        await CacheAsync(sut, user);
        var cached = await CachedAsync(sut, user.Id);

        Assert.NotNull(cached);
        Assert.NotSame(user, cached);
        Assert.Equal(
            (user.Id, user.Email, user.FullName, false, user.CreatedBy),
            (cached!.Id, cached.Email, cached.FullName, cached.IsActive, cached.CreatedBy));
    }

    [Fact]
    public async Task GetOrLoadAsync_NeverCachesPasswordHash()
    {
        var user = NewUser();

        await CacheAsync(CreateSut(), user);

        var json = (string?)await Database.StringGetAsync($"user:{user.Id}");
        Assert.NotNull(json);
        Assert.DoesNotContain(nameof(User.PasswordHash), json);
        Assert.DoesNotContain("super-secret-hash", json);
    }

    [Theory]
    [InlineData(null, 30)]
    [InlineData(120, 120)]
    public async Task GetOrLoadAsync_UsesConfiguredTtlOrTheDefault(int? configured, int expectedSeconds)
    {
        var user = NewUser();

        await CacheAsync(CreateSut(ttlSeconds: configured), user);

        var ttl = await Database.KeyTimeToLiveAsync($"user:{user.Id}");
        Assert.InRange(ttl!.Value, TimeSpan.FromSeconds(expectedSeconds - 5), TimeSpan.FromSeconds(expectedSeconds));
    }

    [Fact]
    public async Task GetOrLoadAsync_CorruptedJson_LoadsAndEvictsEntry()
    {
        var userId = Guid.NewGuid();
        await Database.StringSetAsync($"user:{userId}", "{ not-valid-json");

        Assert.Null(await CachedAsync(CreateSut(), userId));
        Assert.False(await Database.KeyExistsAsync($"user:{userId}"));
    }

    [Fact]
    public async Task GetOrLoadAsync_CacheMiss_LoadsAndCaches()
    {
        var user = NewUser();
        var sut = CreateSut();
        var loads = 0;

        await sut.GetOrLoadAsync(user.Id, _ => { loads++; return Task.FromResult<User?>(user); });
        var second = await sut.GetOrLoadAsync(user.Id, _ => { loads++; return Task.FromResult<User?>(user); });

        Assert.Equal(1, loads);
        Assert.Equal(user.Id, second!.Id);
    }

    [Fact]
    public async Task GetOrLoadAsync_UserNotFound_CachesNothing()
    {
        var userId = Guid.NewGuid();

        Assert.Null(await CreateSut().GetOrLoadAsync(userId, _ => Task.FromResult<User?>(null)));
        Assert.False(await Database.KeyExistsAsync($"user:{userId}"));
    }

    [Fact]
    public async Task GetOrLoadAsync_InvalidatedWhileLoading_DoesNotCacheWhatItLoaded()
    {
        var stale = NewUser();
        var sut = CreateSut();

        var loaded = await sut.GetOrLoadAsync(stale.Id, async _ =>
        {
            await sut.InvalidateAsync(stale.Id);
            return stale;
        });

        Assert.Same(stale, loaded);
        Assert.False(await Database.KeyExistsAsync($"user:{stale.Id}"));
    }

    [Fact]
    public async Task InvalidateAsync_RemovesTheEntry()
    {
        var user = NewUser();
        var sut = CreateSut();
        await CacheAsync(sut, user);

        await sut.InvalidateAsync(user.Id);

        Assert.Null(await CachedAsync(sut, user.Id));
    }

    [Fact]
    public async Task RedisUnavailable_FallsBackToTheLoader()
    {
        await using var down = await ConnectionMultiplexer.ConnectAsync("localhost:1,abortConnect=false,connectTimeout=100");
        var user = NewUser();
        var sut = CreateSut(down);

        Assert.Same(user, await sut.GetOrLoadAsync(user.Id, _ => Task.FromResult<User?>(user)));
        await sut.InvalidateAsync(user.Id);
    }
}
