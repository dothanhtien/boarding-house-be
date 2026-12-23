using BoardingHouse.Domain.Identity;

namespace BoardingHouse.UnitTests.Entities;

public class RefreshTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 7, 8, 0, 0, TimeSpan.Zero);

    private static RefreshToken NewToken() =>
        RefreshToken.Issue(Guid.NewGuid(), "hash", Now.AddDays(7), "127.0.0.1", "agent", Now);

    [Fact]
    public void Issue_SetsFieldsAndIsNotRevoked()
    {
        var token = NewToken();

        Assert.Equal(("hash", Now.AddDays(7), "127.0.0.1", "agent", Now),
            (token.TokenHash, token.ExpiresAt, token.IpAddress, token.UserAgent, token.CreatedAt));
        Assert.False(token.IsRevoked);
        Assert.False(token.IsExpiredAt(Now));
        Assert.True(token.IsExpiredAt(Now.AddDays(8)));
    }

    [Fact]
    public void Revoke_AlreadyRevoked_KeepsTheFirstReason()
    {
        var token = NewToken();

        token.Revoke(RevokedReason.Logout, Now);
        token.Revoke(RevokedReason.Suspicious, Now.AddMinutes(1));

        Assert.Equal(((DateTimeOffset?)Now, (RevokedReason?)RevokedReason.Logout), (token.RevokedAt, token.RevokedReason));
    }

    [Fact]
    public void RotateTo_RevokesAndLinksToTheNextToken()
    {
        var token = NewToken();
        var later = Now.AddHours(1);

        var next = token.RotateTo("next-hash", later.AddDays(7), "10.0.0.1", "agent-2", later);

        Assert.Equal((token.UserId, "next-hash", later), (next.UserId, next.TokenHash, next.CreatedAt));
        Assert.Equal(((DateTimeOffset?)later, (RevokedReason?)RevokedReason.Rotation, (Guid?)next.Id),
            (token.RevokedAt, token.RevokedReason, token.ReplacedById));
    }

    [Fact]
    public void RotateTo_RevokedOrExpired_Throws()
    {
        var revoked = NewToken();
        revoked.Revoke(RevokedReason.Logout, Now);

        Assert.Throws<InvalidOperationException>(() => revoked.RotateTo("x", Now.AddDays(7), null, null, Now));
        Assert.Throws<InvalidOperationException>(() => NewToken().RotateTo("x", Now.AddDays(30), null, null, Now.AddDays(8)));
    }

    [Fact]
    public void Reissue_RotatedToken_IssuesATokenLinkedBackToIt_UpToTheLimit()
    {
        var token = NewToken();
        var replacement = token.RotateTo("replacement-hash", Now.AddDays(7), null, null, Now);
        var later = Now.AddSeconds(5);

        var reissued = token.Reissue("reissued-hash", later.AddDays(7), "10.0.0.1", "agent-2", later);

        Assert.Equal((token.UserId, "reissued-hash", later, (Guid?)token.Id),
            (reissued.UserId, reissued.TokenHash, reissued.CreatedAt, reissued.ReissuedFromId));
        Assert.Equal(((Guid?)replacement.Id, 1), (token.ReplacedById, token.ReissueCount));

        for (var i = 1; i < RefreshToken.MaxReissues; i++)
        {
            Assert.True(token.CanBeReissuedWithin(TimeSpan.FromSeconds(30), later));
            token.Reissue($"reissued-hash-{i}", later.AddDays(7), null, null, later);
        }

        Assert.False(token.CanBeReissuedWithin(TimeSpan.FromSeconds(30), later));
        Assert.Throws<InvalidOperationException>(() => token.Reissue("x", later.AddDays(7), null, null, later));
    }

    [Fact]
    public void CanBeReissuedWithin_OnlyARotationInsideThePeriod()
    {
        var rotated = NewToken();
        rotated.RotateTo("next", Now.AddDays(7), null, null, Now);
        var loggedOut = NewToken();
        loggedOut.Revoke(RevokedReason.Logout, Now);

        Assert.True(rotated.CanBeReissuedWithin(TimeSpan.FromSeconds(30), Now.AddSeconds(29)));
        Assert.False(rotated.CanBeReissuedWithin(TimeSpan.FromSeconds(30), Now.AddSeconds(31)));
        Assert.False(loggedOut.CanBeReissuedWithin(TimeSpan.FromSeconds(30), Now));
        Assert.Throws<InvalidOperationException>(() => loggedOut.Reissue("x", Now.AddDays(7), null, null, Now));
    }
}
