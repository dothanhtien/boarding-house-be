using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Identity;

public class Permission : AuditableEntity, IAggregateRoot
{
    public string Resource { get; private set; } = null!;
    public string Action { get; private set; } = null!;
    public string? Description { get; private set; }

    public IReadOnlyCollection<RolePermission> RolePermissions { get; private set; } = new List<RolePermission>();

    public string Key => $"{Resource}:{Action}";

    private Permission() { }

    public static Permission Create(string resource, string action, string? description, Guid createdBy)
    {
        if (string.IsNullOrWhiteSpace(resource) || string.IsNullOrWhiteSpace(action))
        {
            throw new DomainException("Resource and Action are required");
        }

        return new Permission
        {
            Resource = resource,
            Action = action,
            Description = description,
            CreatedBy = createdBy
        };
    }
}
