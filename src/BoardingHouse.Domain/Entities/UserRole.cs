using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Entities.Enums;

namespace BoardingHouse.Domain.Entities;

public class UserRole : BaseEntity
{
    public Guid UserId { get; private set; }
    public User? User { get; private set; }

    public Guid RoleId { get; private set; }
    public Role? Role { get; private set; }

    private UserRole() { }

    public static UserRole Create(Guid userId, Role role, Guid createdBy)
    {
        if (role.Scope != RoleScope.Platform)
        {
            throw new DomainException("Role must be a platform-scoped role");
        }

        if (!role.IsActive)
        {
            throw new DomainException("Role is inactive");
        }

        return new UserRole { UserId = userId, RoleId = role.Id, CreatedBy = createdBy };
    }
}
