using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Organizations;

namespace BoardingHouse.Domain.Identity;

public class User : BaseEntity, IAggregateRoot
{
    public string? Email { get; private set; }
    public DateTimeOffset? EmailVerifiedAt { get; private set; }
    public bool EmailVerificationRequired { get; private set; }
    public string? Phone { get; private set; }
    public string PasswordHash { get; private set; } = null!;
    public DateTimeOffset? PasswordChangedAt { get; private set; }
    public long PasswordVersion => PasswordChangedAt?.ToUnixTimeMilliseconds() ?? 0;
    public string FullName { get; private set; } = null!;
    public DateTimeOffset? LastLoginAt { get; private set; }
    public bool IsActive { get; private set; } = true;

    public bool IsAwaitingEmailVerification => EmailVerificationRequired && EmailVerifiedAt is null;

    public bool CanReceiveEmail => Email is not null && !IsAwaitingEmailVerification;

    public IReadOnlyCollection<UserRole> UserRoles { get; private set; } = new List<UserRole>();
    public IReadOnlyCollection<OrganizationMember> OrganizationMembers { get; private set; } = new List<OrganizationMember>();

    private User() { }

    public static User Register(
        EmailAddress? email,
        PhoneNumber? phone,
        string passwordHash,
        string fullName,
        Guid createdBy,
        Role? platformRole = null,
        bool requireEmailVerification = false)
    {
        EnsureHasContact(email?.Value, phone?.Value);

        var user = new User
        {
            Email = email?.Value,
            Phone = phone?.Value,
            PasswordHash = passwordHash,
            EmailVerificationRequired = requireEmailVerification && email is not null,
            CreatedBy = createdBy
        };

        user.Rename(fullName);

        if (platformRole is not null)
        {
            user.UserRoles = new List<UserRole> { UserRole.Create(user.Id, platformRole, createdBy) };
        }

        return user;
    }

    public void ChangeEmail(EmailAddress? email)
    {
        EnsureHasContact(email?.Value, Phone);
        if (email?.Value == Email)
        {
            return;
        }

        Email = email?.Value;
        // A verification proves the old address only: the new one must be verified on its own
        EmailVerifiedAt = null;
    }

    public void ChangePhone(PhoneNumber? phone)
    {
        EnsureHasContact(Email, phone?.Value);
        Phone = phone?.Value;
    }

    public void Rename(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            throw new DomainException("FullName is required");
        }

        FullName = fullName;
    }

    public void SetActive(bool isActive, DateTimeOffset now)
    {
        if (IsActive && !isActive)
        {
            // Without this, the refresh tokens of before the deactivation would work again after a reactivation
            Raise(new UserDeactivated(Id, now));
        }

        IsActive = isActive;
    }

    public void RecordLogin(DateTimeOffset now) => LastLoginAt = now;

    public void ChangePassword(string passwordHash, DateTimeOffset now) =>
        SetPassword(passwordHash, RevokedReason.PasswordChanged, now);

    public void ResetPassword(string passwordHash, DateTimeOffset now)
    {
        SetPassword(passwordHash, RevokedReason.PasswordReset, now);
        VerifyEmail(now);
    }

    public void VerifyEmail(DateTimeOffset now)
    {
        if (Email is null)
        {
            throw new InvalidOperationException("A user without an email has nothing to verify");
        }

        EmailVerifiedAt ??= now;
    }

    private void SetPassword(string passwordHash, RevokedReason reason, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        PasswordHash = passwordHash;
        // Whole ms, as PasswordVersion: Postgres keeps microseconds, so a reloaded user could disagree with a new token
        PasswordChangedAt = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        Raise(new PasswordChanged(Id, reason, now));
    }

    private static void EnsureHasContact(string? email, string? phone)
    {
        if (email is null && phone is null)
        {
            throw new DomainException("A user must have an email or a phone");
        }
    }
}
