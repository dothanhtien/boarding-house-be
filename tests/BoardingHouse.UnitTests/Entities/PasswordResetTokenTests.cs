using BoardingHouse.Domain.Identity;

namespace BoardingHouse.UnitTests.Entities;

public class PasswordResetTokenTests
{
    private static readonly string Hash = new('a', PasswordResetToken.TokenHashLength);
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Issue_ExpiresAfterOneHour()
    {
        var token = PasswordResetToken.Issue(Guid.NewGuid(), "user@test.com", Hash, Now);

        Assert.Equal(Now.AddHours(1), token.ExpiresAt);
        Assert.False(token.IsExpired(Now.AddMinutes(59)));
        Assert.True(token.IsExpired(Now.AddHours(1)));
    }

    [Fact]
    public void Reissue_ReplacesTheHashAndRestartsTheLifetime()
    {
        var token = PasswordResetToken.Issue(Guid.NewGuid(), "user@test.com", Hash, Now);
        var newHash = new string('b', PasswordResetToken.TokenHashLength);

        token.Reissue("user@test.com", newHash, Now.AddMinutes(30));

        Assert.Equal(newHash, token.TokenHash);
        Assert.Equal(Now.AddMinutes(90), token.ExpiresAt);
        Assert.Equal(Now, token.CreatedAt);
    }

    [Fact]
    public void IsOutdatedBy_APasswordChangeAfterTheLinkWasMailed()
    {
        var token = PasswordResetToken.Issue(Guid.NewGuid(), "user@test.com", Hash, Now);

        Assert.False(token.IsOutdatedBy(null));
        Assert.False(token.IsOutdatedBy(Now.AddMinutes(-1)));
        Assert.True(token.IsOutdatedBy(Now.AddMinutes(1)));

        token.Reissue("user@test.com", Hash, Now.AddMinutes(10));
        Assert.False(token.IsOutdatedBy(Now.AddMinutes(1)));
    }

    [Fact]
    public void Issue_WithSomethingElseThanAHash_Throws() =>
        Assert.Throws<ArgumentException>(() => PasswordResetToken.Issue(Guid.NewGuid(), "user@test.com", "raw-token", Now));

    [Theory]
    [InlineData("user@test.com", true)]
    [InlineData("USER@test.com", true)]
    [InlineData("other@test.com", false)]
    [InlineData(null, false)]
    public void IsFor_MatchesTheAddressTheLinkWasSentTo(string? email, bool expected) =>
        Assert.Equal(expected, PasswordResetToken.Issue(Guid.NewGuid(), "user@test.com", Hash, Now).IsFor(email));
}
