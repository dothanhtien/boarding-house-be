namespace BoardingHouse.Domain.Entities;

public class RolePermission
{
    public Guid RoleId { get; private set; }
    public Role? Role { get; private set; }

    public Guid PermissionId { get; private set; }
    public Permission? Permission { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public Guid CreatedBy { get; private set; }

    private RolePermission() { }

    public RolePermission(Guid roleId, Guid permissionId, Guid createdBy, DateTimeOffset createdAt)
    {
        RoleId = roleId;
        PermissionId = permissionId;
        CreatedBy = createdBy;
        CreatedAt = createdAt;
    }
}
