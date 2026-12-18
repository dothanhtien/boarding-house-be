using BoardingHouse.Domain.Identity;

namespace BoardingHouse.UnitTests.Entities;

public class EmailVerificationTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
    private static readonly string HashA = new('a', EmailVerificationToken.TokenHashLength);
    private static readonly string HashB = new('b', EmailVerificationToken.TokenHashLength);

    [Fact]
    public void Issue_ExpiresAfter24Hours()
    {
        var token = EmailVerificationToken.Issue(Guid.NewGuid(), "user@test.com", HashA, Now);

        Assert.Equal(Now.AddHours(24), token.ExpiresAt);
        Assert.False(token.IsExpired(Now.AddHours(24).AddTicks(-1)));
        Assert.True(token.IsExpired(Now.AddHours(24)));
    }

    [Fact]
    public void Reissue_ReplacesTheHashAndRestartsTheLifetime()
    {
        var token = EmailVerificationToken.Issue(Guid.NewGuid(), "user@test.com", HashA, Now);

        token.Reissue("new@test.com", HashB, Now.AddHours(20));

        Assert.Equal(HashB, token.TokenHash);
        Assert.Equal("new@test.com", token.Email);
        Assert.Equal(Now.AddHours(44), token.ExpiresAt);
        Assert.Equal(Now, token.CreatedAt);
    }

    [Fact]
    public void Issue_WithSomethingElseThanAHash_Throws() =>
        Assert.Throws<ArgumentException>(() => EmailVerificationToken.Issue(Guid.NewGuid(), "user@test.com", "raw-token", Now));

    [Theory]
    [InlineData("user@test.com", true)]
    [InlineData("USER@test.com", true)]
    [InlineData("other@test.com", false)]
    [InlineData(null, false)]
    public void IsFor_MatchesTheAddressTheLinkWasSentTo(string? email, bool expected) =>
        Assert.Equal(expected, EmailVerificationToken.Issue(Guid.NewGuid(), "user@test.com", HashA, Now).IsFor(email));
}
