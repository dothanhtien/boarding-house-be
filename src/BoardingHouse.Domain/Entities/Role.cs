using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Entities.Enums;

namespace BoardingHouse.Domain.Entities;

public class Role : BaseEntity, IAggregateRoot
{
    private readonly List<RolePermission> _rolePermissions = [];

    public string Name { get; private set; } = null!;
    public string Slug { get; private set; } = null!;

    public RoleScope Scope { get; private set; }

    public string? Description { get; private set; }
    public bool IsSystem { get; private set; }
    public bool IsActive { get; private set; } = true;

    public IReadOnlyCollection<RolePermission> RolePermissions => _rolePermissions;
    public IReadOnlyCollection<UserRole> UserRoles { get; private set; } = new List<UserRole>();

    private Role() { }

    public static Role CreateSystem(string slug, string name, string? description, RoleScope scope, Guid createdBy)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            throw new DomainException("Slug is required");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("Name is required");
        }

        return new Role
        {
            Slug = slug,
            Name = name,
            Description = description,
            Scope = scope,
            IsSystem = true,
            CreatedBy = createdBy
        };
    }

    public bool Grant(Permission permission, Guid grantedBy, DateTimeOffset now)
    {
        if (_rolePermissions.Any(rp => rp.PermissionId == permission.Id))
        {
            return false;
        }

        _rolePermissions.Add(new RolePermission(Id, permission.Id, grantedBy, now));
        return true;
    }

    public IReadOnlyList<RolePermission> RevokeAllExcept(IReadOnlySet<Guid> permissionIds)
    {
        var revoked = _rolePermissions.Where(rp => !permissionIds.Contains(rp.PermissionId)).ToList();
        foreach (var rolePermission in revoked)
        {
            _rolePermissions.Remove(rolePermission);
        }

        return revoked;
    }
}
