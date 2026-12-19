using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Infrastructure.Services.Throttling;

namespace BoardingHouse.UnitTests.Services.EmailVerification;

public class EmailVerificationThrottleTests
{
    private static EmailVerificationThrottle CreateSut(EmailVerificationLimits limits) => new(
        new DistributedAttemptLimiter(
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())),
            NullLogger<DistributedAttemptLimiter>.Instance),
        Options.Create(new EmailVerificationOptions { Limits = limits }));

    [Fact]
    public async Task SameAddress_WithinTheCooldown_IsRejectedUntilItEnds()
    {
        var sut = CreateSut(new EmailVerificationLimits { ResendCooldown = TimeSpan.FromSeconds(60) });

        Assert.True((await sut.TryAcquireAsync("user@test.com", null)).Allowed);
        var second = await sut.TryAcquireAsync("user@test.com", null);

        Assert.False(second.Allowed);
        Assert.InRange(second.RetryAfter, TimeSpan.FromSeconds(55), TimeSpan.FromSeconds(60));
        Assert.True((await sut.TryAcquireAsync("other@test.com", null)).Allowed);
    }

    [Fact]
    public async Task SameAddress_PastTheDailyLimit_IsRejected()
    {
        var sut = CreateSut(new EmailVerificationLimits { ResendCooldown = TimeSpan.FromMilliseconds(1), DailyPerEmail = 2 });

        Assert.True((await sut.TryAcquireAsync("user@test.com", null)).Allowed);
        await Task.Delay(10);
        Assert.True((await sut.TryAcquireAsync("user@test.com", null)).Allowed);
        await Task.Delay(10);
        var third = await sut.TryAcquireAsync("user@test.com", null);

        Assert.False(third.Allowed);
        Assert.True(third.RetryAfter > TimeSpan.FromHours(23));
    }

    [Fact]
    public async Task SameIp_PastTheHourlyLimit_IsRejectedForAnyAddress()
    {
        var sut = CreateSut(new EmailVerificationLimits { HourlyPerIp = 2 });

        Assert.True((await sut.TryAcquireAsync("a@test.com", "203.0.113.7")).Allowed);
        Assert.True((await sut.TryAcquireAsync("b@test.com", "203.0.113.7")).Allowed);

        Assert.False((await sut.TryAcquireAsync("c@test.com", "203.0.113.7")).Allowed);
        Assert.True((await sut.TryAcquireAsync("c@test.com", "198.51.100.1")).Allowed);
    }
}
