using BoardingHouse.Domain.Identity;

namespace BoardingHouse.UnitTests.Fixtures;

// RefreshToken's constructor is private: tests issue tokens like AuthService does
internal static class TestRefreshTokens
{
    public static RefreshToken New(
        Guid userId,
        string tokenHash,
        DateTimeOffset? expiresAt = null,
        DateTimeOffset? revokedAt = null,
        RevokedReason revokedReason = RevokedReason.Logout)
    {
        var token = RefreshToken.Issue(
            userId, tokenHash, expiresAt ?? DateTimeOffset.UtcNow.AddDays(1), ipAddress: null, userAgent: null,
            DateTimeOffset.UtcNow);
        if (revokedAt is { } at)
        {
            token.Revoke(revokedReason, at);
        }

        return token;
    }
}
