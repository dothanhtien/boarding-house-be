using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.Authentication;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Services.Authentication;

public class LoginThrottleTests
{
    private const string Ip = "203.0.113.7";
    private const string OtherIp = "198.51.100.1";

    private static LoginThrottle CreateSut(int perIdentifierFromIp = 2, int perIdentifier = 50, int perIp = 3) => new(
        new InMemoryAttemptLimiter(),
        Options.Create(new AuthOptions
        {
            LoginLimits = new LoginLimits
            {
                FailuresPerIdentifierFromIp = perIdentifierFromIp,
                FailuresPerIdentifier = perIdentifier,
                FailuresPerIp = perIp
            }
        }));

    [Fact]
    public async Task Identifier_PastItsFailures_IsRejectedWhatever_TheCase()
    {
        var sut = CreateSut();

        Assert.True((await sut.TryBeginAsync("user@test.com", null)).Allowed);
        Assert.True((await sut.TryBeginAsync("USER@test.com", null)).Allowed);

        var result = await sut.TryBeginAsync("user@test.com", null);
        Assert.False(result.Allowed);
        Assert.True(result.RetryAfter > TimeSpan.FromMinutes(14));
        Assert.True((await sut.TryBeginAsync("other@test.com", null)).Allowed);
    }

    [Fact]
    public async Task Identifier_LockedFromOneIp_StillSignsInFromAnother()
    {
        var sut = CreateSut(perIdentifierFromIp: 2, perIp: 10);

        await sut.TryBeginAsync("user@test.com", Ip);
        await sut.TryBeginAsync("user@test.com", Ip);

        Assert.False((await sut.TryBeginAsync("user@test.com", Ip)).Allowed);
        Assert.True((await sut.TryBeginAsync("user@test.com", OtherIp)).Allowed);
    }

    [Fact]
    public async Task Identifier_PastItsFailuresFromEveryIp_IsRejectedFromAnyIp()
    {
        var sut = CreateSut(perIdentifierFromIp: 5, perIdentifier: 3, perIp: 10);

        await sut.TryBeginAsync("user@test.com", "203.0.113.1");
        await sut.TryBeginAsync("user@test.com", "203.0.113.2");
        await sut.TryBeginAsync("user@test.com", "203.0.113.3");

        Assert.False((await sut.TryBeginAsync("user@test.com", "203.0.113.4")).Allowed);
        Assert.True((await sut.TryBeginAsync("other@test.com", "203.0.113.4")).Allowed);
    }

    [Fact]
    public async Task Ip_PastItsFailures_IsRejectedForEveryIdentifier()
    {
        var sut = CreateSut(perIdentifierFromIp: 5, perIp: 3);

        await sut.TryBeginAsync("a@test.com", Ip);
        await sut.TryBeginAsync("b@test.com", Ip);
        await sut.TryBeginAsync("c@test.com", Ip);

        Assert.False((await sut.TryBeginAsync("d@test.com", Ip)).Allowed);
        Assert.True((await sut.TryBeginAsync("d@test.com", OtherIp)).Allowed);
    }

    [Fact]
    public async Task Refused_CountsOnNoLimit()
    {
        var sut = CreateSut(perIdentifierFromIp: 1, perIp: 2);
        await sut.TryBeginAsync("user@test.com", Ip);

        Assert.False((await sut.TryBeginAsync("user@test.com", Ip)).Allowed);

        Assert.True((await sut.TryBeginAsync("other@test.com", Ip)).Allowed);
    }

    [Fact]
    public async Task InParallel_AllowsNoMoreThanTheLimit()
    {
        var sut = CreateSut(perIdentifierFromIp: 3, perIp: 100);

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => sut.TryBeginAsync("user@test.com", Ip)));

        Assert.Equal(3, results.Count(r => r.Allowed));
    }

    [Fact]
    public async Task Succeeded_ClearsThisIpAndTakesBackOnlyThisAttemptElsewhere()
    {
        var sut = CreateSut(perIdentifierFromIp: 2, perIdentifier: 2, perIp: 2);
        await sut.TryBeginAsync("other@test.com", Ip);
        await sut.TryBeginAsync("user@test.com", OtherIp);
        await sut.TryBeginAsync("user@test.com", Ip);

        await sut.SucceededAsync("user@test.com", Ip);

        Assert.True((await sut.TryBeginAsync("user@test.com", Ip)).Allowed);
        Assert.False((await sut.TryBeginAsync("user@test.com", "203.0.113.9")).Allowed);
        Assert.False((await sut.TryBeginAsync("third@test.com", Ip)).Allowed);
    }

    [Fact]
    public async Task Reset_ClearsTheIdentifierFromEveryIpButNotTheIps()
    {
        var sut = CreateSut(perIdentifierFromIp: 2, perIdentifier: 4, perIp: 2);
        await sut.TryBeginAsync("user@test.com", Ip);
        await sut.TryBeginAsync("user@test.com", Ip);
        await sut.TryBeginAsync("user@test.com", OtherIp);
        await sut.TryBeginAsync("user@test.com", OtherIp);

        await sut.ResetAsync("user@test.com");

        Assert.True((await sut.TryBeginAsync("user@test.com", null)).Allowed);
        Assert.False((await sut.TryBeginAsync("user@test.com", Ip)).Allowed);
        Assert.True((await sut.TryBeginAsync("user@test.com", "203.0.113.9")).Allowed);
    }
}
