using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Identity;

public class RefreshToken : Entity, IAggregateRoot
{
    // Tabs sharing the cookie refresh together when the access token expires; more copies than this is a replay
    public const int MaxReissues = 5;

    public Guid UserId { get; private set; }
    public User? User { get; private set; }

    public string TokenHash { get; private set; } = null!;
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public RevokedReason? RevokedReason { get; private set; }
    public Guid? ReplacedById { get; private set; }
    public int ReissueCount { get; private set; }
    public Guid? ReissuedFromId { get; private set; }
    public string? IpAddress { get; private set; }
    public string? UserAgent { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public bool IsRevoked => RevokedAt is not null;

    public bool IsExpiredAt(DateTimeOffset now) => ExpiresAt < now;

    public bool WasRotatedWithin(TimeSpan period, DateTimeOffset now) =>
        RevokedReason == Identity.RevokedReason.Rotation && RevokedAt > now - period;

    public bool CanBeReissuedWithin(TimeSpan period, DateTimeOffset now) =>
        ReissueCount < MaxReissues && WasRotatedWithin(period, now);

    private RefreshToken() { }

    public static RefreshToken Issue(
        Guid userId, string tokenHash, DateTimeOffset expiresAt, string? ipAddress, string? userAgent, DateTimeOffset now)
    {
        return new RefreshToken
        {
            UserId = userId,
            TokenHash = tokenHash,
            ExpiresAt = expiresAt,
            IpAddress = ipAddress,
            UserAgent = userAgent,
            CreatedAt = now
        };
    }

    public void Revoke(RevokedReason reason, DateTimeOffset now)
    {
        if (IsRevoked)
        {
            return;
        }

        RevokedAt = now;
        RevokedReason = reason;
    }

    public RefreshToken RotateTo(
        string newTokenHash, DateTimeOffset expiresAt, string? ipAddress, string? userAgent, DateTimeOffset now)
    {
        if (IsRevoked || IsExpiredAt(now))
        {
            throw new InvalidOperationException("Only an active refresh token can be rotated");
        }

        var next = Issue(UserId, newTokenHash, expiresAt, ipAddress, userAgent, now);
        Revoke(Identity.RevokedReason.Rotation, now);
        ReplacedById = next.Id;

        return next;
    }

    public RefreshToken Reissue(
        string newTokenHash, DateTimeOffset expiresAt, string? ipAddress, string? userAgent, DateTimeOffset now)
    {
        if (RevokedReason != Identity.RevokedReason.Rotation || ReissueCount >= MaxReissues)
        {
            throw new InvalidOperationException("Only a rotated refresh token below its reissue limit can be reissued");
        }

        ReissueCount++;
        var next = Issue(UserId, newTokenHash, expiresAt, ipAddress, userAgent, now);
        next.ReissuedFromId = Id;
        return next;
    }
}
