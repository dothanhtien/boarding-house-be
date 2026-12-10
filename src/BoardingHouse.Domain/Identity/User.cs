using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Organizations;

namespace BoardingHouse.Domain.Identity;

public class User : BaseEntity, IAggregateRoot
{
    public string? Email { get; private set; }
    public DateTimeOffset? EmailVerifiedAt { get; private set; }
    public string? Phone { get; private set; }
    public string PasswordHash { get; private set; } = null!;
    public string FullName { get; private set; } = null!;
    public DateTimeOffset? LastLoginAt { get; private set; }
    public bool IsActive { get; private set; } = true;

    public IReadOnlyCollection<RefreshToken> RefreshTokens { get; private set; } = new List<RefreshToken>();
    public IReadOnlyCollection<UserRole> UserRoles { get; private set; } = new List<UserRole>();
    public IReadOnlyCollection<OrganizationMember> OrganizationMembers { get; private set; } = new List<OrganizationMember>();

    private User() { }

    public static User Register(
        EmailAddress? email,
        PhoneNumber? phone,
        string passwordHash,
        string fullName,
        Guid createdBy,
        Role? platformRole = null)
    {
        EnsureHasContact(email?.Value, phone?.Value);

        var user = new User
        {
            Email = email?.Value,
            Phone = phone?.Value,
            PasswordHash = passwordHash,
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
        Email = email?.Value;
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

    public void SetActive(bool isActive) => IsActive = isActive;

    public void RecordLogin(DateTimeOffset now) => LastLoginAt = now;

    private static void EnsureHasContact(string? email, string? phone)
    {
        if (email is null && phone is null)
        {
            throw new DomainException("A user must have an email or a phone");
        }
    }
}
