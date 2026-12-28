using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using BoardingHouse.Application.Services.Throttling;
using BoardingHouse.Infrastructure.Services.Throttling;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Services.Throttling;

public class RedisAttemptLimiterTests : IAsyncLifetime
{
    private TestRedisDatabase _redis = null!;
    private RedisAttemptLimiter _sut = null!;

    public async Task InitializeAsync()
    {
        _redis = await SharedTestInfrastructure.RentRedisDatabaseAsync();
        _sut = new RedisAttemptLimiter(_redis.Connection, NullLogger<RedisAttemptLimiter>.Instance);
    }

    public Task DisposeAsync() => SharedTestInfrastructure.ReturnRedisDatabaseAsync(_redis);

    [Fact]
    public async Task TryAcquire_UpToTheLimit_AllowsThenRejectsWithWhatIsLeftOfTheWindow()
    {
        Assert.True((await _sut.TryAcquireAsync("k", 2, TimeSpan.FromMinutes(1))).Allowed);
        Assert.True((await _sut.TryAcquireAsync("k", 2, TimeSpan.FromMinutes(1))).Allowed);
        var third = await _sut.TryAcquireAsync("k", 2, TimeSpan.FromMinutes(1));

        Assert.False(third.Allowed);
        Assert.InRange(third.RetryAfter, TimeSpan.FromSeconds(55), TimeSpan.FromMinutes(1));
        Assert.True((await _sut.TryAcquireAsync("other", 2, TimeSpan.FromMinutes(1))).Allowed);
    }

    [Fact]
    public async Task TryAcquire_InParallel_AllowsExactlyTheLimit()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 50)
            .Select(_ => _sut.TryAcquireAsync("k", 5, TimeSpan.FromMinutes(1))));

        Assert.Equal(5, results.Count(r => r.Allowed));
    }

    [Fact]
    public async Task TryAcquire_SeveralKeys_CountsOnNoneWhenOneIsFull()
    {
        await _sut.TryAcquireAsync("full", 1, TimeSpan.FromMinutes(1));

        var result = await _sut.TryAcquireAsync(
            [new AttemptLimit("free", 1, TimeSpan.FromMinutes(1)), new AttemptLimit("full", 1, TimeSpan.FromHours(1))]);

        Assert.False(result.Allowed);
        Assert.True((await _sut.TryAcquireAsync("free", 1, TimeSpan.FromMinutes(1))).Allowed);
    }

    [Fact]
    public async Task TryAcquire_AfterTheWindowEnded_StartsANewOne()
    {
        await _sut.TryAcquireAsync("k", 1, TimeSpan.FromMilliseconds(100));
        await Task.Delay(200);

        Assert.True((await _sut.TryAcquireAsync("k", 1, TimeSpan.FromMinutes(1))).Allowed);
    }

    [Fact]
    public async Task Release_TakesBackOneAttempt()
    {
        await _sut.TryAcquireAsync("k", 1, TimeSpan.FromMinutes(1));

        await _sut.ReleaseAsync("k");

        Assert.True((await _sut.TryAcquireAsync("k", 1, TimeSpan.FromMinutes(1))).Allowed);
    }

    [Fact]
    public async Task Release_WithNothingRecorded_LeavesNoCounterBehind()
    {
        await _sut.ReleaseAsync("k");

        Assert.False(await _redis.Connection.GetDatabase().KeyExistsAsync("attempts:k"));
    }

    [Fact]
    public async Task Reset_ForgetsTheAttempts()
    {
        await _sut.TryAcquireAsync("k", 1, TimeSpan.FromMinutes(1));

        await _sut.ResetAsync("k");

        Assert.True((await _sut.TryAcquireAsync("k", 1, TimeSpan.FromMinutes(1))).Allowed);
    }

    [Fact]
    public async Task ResetGroup_ForgetsEveryCounterOfTheGroupOnly()
    {
        await _sut.TryAcquireAsync([new AttemptLimit("a", 1, TimeSpan.FromMinutes(1), "g")]);
        await _sut.TryAcquireAsync([new AttemptLimit("b", 1, TimeSpan.FromMinutes(1), "g"), new AttemptLimit("c", 1, TimeSpan.FromMinutes(1))]);

        await _sut.ResetGroupAsync("g");

        Assert.True((await _sut.TryAcquireAsync("a", 1, TimeSpan.FromMinutes(1))).Allowed);
        Assert.True((await _sut.TryAcquireAsync("b", 1, TimeSpan.FromMinutes(1))).Allowed);
        Assert.False((await _sut.TryAcquireAsync("c", 1, TimeSpan.FromMinutes(1))).Allowed);
        Assert.False(await _redis.Connection.GetDatabase().KeyExistsAsync("attempt-groups:g"));
    }

    [Fact]
    public async Task Group_LivesAsLongAsItsLongestCounter()
    {
        await _sut.TryAcquireAsync([
            new AttemptLimit("long", 5, TimeSpan.FromMinutes(10), "g"),
            new AttemptLimit("short", 5, TimeSpan.FromMinutes(1), "g")
        ]);
        await _sut.TryAcquireAsync([new AttemptLimit("short", 5, TimeSpan.FromMinutes(1), "g")]);

        var ttl = await _redis.Connection.GetDatabase().KeyTimeToLiveAsync("attempt-groups:g");
        Assert.InRange(ttl!.Value, TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10));
    }

    [Fact]
    public async Task RedisUnavailable_AllowsAndDoesNotThrow()
    {
        await using var down = await ConnectionMultiplexer.ConnectAsync("localhost:1,abortConnect=false,connectTimeout=100");
        var sut = new RedisAttemptLimiter(down, NullLogger<RedisAttemptLimiter>.Instance);

        Assert.True((await sut.TryAcquireAsync("k", 0, TimeSpan.FromMinutes(1))).Allowed);
        await sut.ReleaseAsync("k");
        await sut.ResetAsync("k");
        await sut.ResetGroupAsync("g");
    }
}
