using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.Throttling;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Services.Email;

public class EmailLinkThrottleTests
{
    private sealed record Sut(EmailLinkThrottle Throttle, EmailLinkLimits Limits)
    {
        public Task<AttemptResult> TryAcquireAsync(string email, string? ipAddress, string purpose = "test") =>
            Throttle.TryAcquireAsync(purpose, Limits, email, ipAddress);
    }

    private static Sut CreateSut(EmailLinkLimits limits) => new(
        new EmailLinkThrottle(new InMemoryAttemptLimiter()),
        limits);

    [Fact]
    public async Task SameAddress_WithinTheCooldown_IsRejectedUntilItEnds()
    {
        var sut = CreateSut(new EmailLinkLimits { ResendCooldown = TimeSpan.FromSeconds(60) });

        Assert.True((await sut.TryAcquireAsync("user@test.com", null)).Allowed);
        var second = await sut.TryAcquireAsync("user@test.com", null);

        Assert.False(second.Allowed);
        Assert.InRange(second.RetryAfter, TimeSpan.FromSeconds(55), TimeSpan.FromSeconds(60));
        Assert.True((await sut.TryAcquireAsync("other@test.com", null)).Allowed);
    }

    [Fact]
    public async Task SameAddress_PastTheDailyLimit_IsRejected()
    {
        var sut = CreateSut(new EmailLinkLimits { ResendCooldown = TimeSpan.FromMilliseconds(1), DailyPerEmail = 2 });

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
        var sut = CreateSut(new EmailLinkLimits { HourlyPerIp = 2 });

        Assert.True((await sut.TryAcquireAsync("a@test.com", "203.0.113.7")).Allowed);
        Assert.True((await sut.TryAcquireAsync("b@test.com", "203.0.113.7")).Allowed);

        Assert.False((await sut.TryAcquireAsync("c@test.com", "203.0.113.7")).Allowed);
        Assert.True((await sut.TryAcquireAsync("c@test.com", "198.51.100.1")).Allowed);
    }

    [Fact]
    public async Task RefusedByTheIpLimit_UsesUpNothingOfTheAddress()
    {
        var sut = CreateSut(new EmailLinkLimits { ResendCooldown = TimeSpan.FromSeconds(60), HourlyPerIp = 1 });
        await sut.TryAcquireAsync("a@test.com", "203.0.113.7");

        Assert.False((await sut.TryAcquireAsync("b@test.com", "203.0.113.7")).Allowed);

        Assert.True((await sut.TryAcquireAsync("b@test.com", "198.51.100.1")).Allowed);
    }

    [Fact]
    public async Task SameAddress_ForAnotherPurpose_HasItsOwnCooldown()
    {
        var sut = CreateSut(new EmailLinkLimits { ResendCooldown = TimeSpan.FromSeconds(60) });

        Assert.True((await sut.TryAcquireAsync("user@test.com", null, "email-verification")).Allowed);

        Assert.False((await sut.TryAcquireAsync("user@test.com", null, "email-verification")).Allowed);
        Assert.True((await sut.TryAcquireAsync("user@test.com", null, "password-reset")).Allowed);
    }
}
