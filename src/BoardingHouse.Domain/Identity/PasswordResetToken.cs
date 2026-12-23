using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Identity;

public class PasswordResetToken : Entity, IAggregateRoot
{
    public const int TokenHashLength = 64;
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    public Guid UserId { get; private set; }
    public string Email { get; private set; } = null!;
    public string TokenHash { get; private set; } = null!;
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private PasswordResetToken() { }

    public static PasswordResetToken Issue(Guid userId, string email, string tokenHash, DateTimeOffset now)
    {
        var token = new PasswordResetToken { UserId = userId, CreatedAt = now };
        token.Reissue(email, tokenHash, now);
        return token;
    }

    public void Reissue(string email, string tokenHash, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        if (tokenHash.Length != TokenHashLength)
        {
            throw new ArgumentException($"A token hash has {TokenHashLength} characters", nameof(tokenHash));
        }

        Email = email;
        TokenHash = tokenHash;
        ExpiresAt = now + Lifetime;
    }

    public bool IsExpired(DateTimeOffset now) => ExpiresAt <= now;

    // A link mailed before the last password change dies with it; ExpiresAt, not CreatedAt: Reissue mails a new link
    public bool IsOutdatedBy(DateTimeOffset? passwordChangedAt) => passwordChangedAt >= ExpiresAt - Lifetime;

    public bool IsFor(string? email) => string.Equals(Email, email, StringComparison.OrdinalIgnoreCase);
}
