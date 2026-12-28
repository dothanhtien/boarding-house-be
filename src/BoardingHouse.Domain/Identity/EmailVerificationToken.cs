using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Identity;

public class EmailVerificationToken : Entity, IAggregateRoot
{
    public const int TokenHashLength = 64;
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public Guid UserId { get; private set; }

    public string Email { get; private set; } = null!;

    public string TokenHash { get; private set; } = null!;
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private EmailVerificationToken() { }

    public static EmailVerificationToken Issue(Guid userId, string email, string tokenHash, DateTimeOffset now)
    {
        var token = new EmailVerificationToken { UserId = userId, CreatedAt = now };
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

    public bool IsFor(string? email) => string.Equals(Email, email, StringComparison.OrdinalIgnoreCase);
}
