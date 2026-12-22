using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.Authentication;
using BoardingHouse.Infrastructure.Services.Throttling;

namespace BoardingHouse.UnitTests.Services.Authentication;

public class LoginThrottleTests
{
    private static LoginThrottle CreateSut(int perIdentifier = 2, int perIp = 3) => new(
        new DistributedAttemptLimiter(
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())),
            NullLogger<DistributedAttemptLimiter>.Instance),
        Options.Create(new AuthOptions
        {
            LoginLimits = new LoginLimits { FailuresPerIdentifier = perIdentifier, FailuresPerIp = perIp }
        }));

    [Fact]
    public async Task Identifier_PastItsFailures_IsRejectedWhatever_TheCase()
    {
        var sut = CreateSut();

        await sut.RecordFailureAsync("user@test.com", null);
        await sut.RecordFailureAsync("USER@test.com", null);

        var result = await sut.CheckAsync("user@test.com", null);
        Assert.False(result.Allowed);
        Assert.True(result.RetryAfter > TimeSpan.FromMinutes(14));
        Assert.True((await sut.CheckAsync("other@test.com", null)).Allowed);
    }

    [Fact]
    public async Task Ip_PastItsFailures_IsRejectedForEveryIdentifier()
    {
        var sut = CreateSut(perIdentifier: 5, perIp: 3);

        await sut.RecordFailureAsync("a@test.com", "203.0.113.7");
        await sut.RecordFailureAsync("b@test.com", "203.0.113.7");
        await sut.RecordFailureAsync("c@test.com", "203.0.113.7");

        Assert.False((await sut.CheckAsync("d@test.com", "203.0.113.7")).Allowed);
        Assert.True((await sut.CheckAsync("d@test.com", "198.51.100.1")).Allowed);
    }

    [Fact]
    public async Task Reset_ClearsTheIdentifierButNotTheIp()
    {
        var sut = CreateSut(perIdentifier: 2, perIp: 2);
        await sut.RecordFailureAsync("user@test.com", "203.0.113.7");
        await sut.RecordFailureAsync("user@test.com", "203.0.113.7");

        await sut.ResetAsync("user@test.com");

        Assert.True((await sut.CheckAsync("user@test.com", null)).Allowed);
        Assert.False((await sut.CheckAsync("user@test.com", "203.0.113.7")).Allowed);
    }
}
