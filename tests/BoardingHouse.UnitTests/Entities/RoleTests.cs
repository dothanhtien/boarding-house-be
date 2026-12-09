using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Entities;
using BoardingHouse.Domain.Entities.Enums;

namespace BoardingHouse.UnitTests.Entities;

public class RoleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);
    private static readonly Guid Granter = Guid.NewGuid();

    private static Role NewRole() => Role.CreateSystem("staff", "Staff", null, RoleScope.Platform, SentinelActors.System);

    private static Permission NewPermission(string action) => Permission.Create("user", action, null, SentinelActors.System);

    [Fact]
    public void CreateSystem_SetsFieldsAndMarksSystem()
    {
        var role = Role.CreateSystem("org-staff", "Organization Staff", "Staff", RoleScope.Organization, SentinelActors.System);

        Assert.Equal("org-staff", role.Slug);
        Assert.Equal("Organization Staff", role.Name);
        Assert.Equal("Staff", role.Description);
        Assert.Equal(RoleScope.Organization, role.Scope);
        Assert.True(role.IsSystem);
        Assert.True(role.IsActive);
        Assert.Equal(SentinelActors.System, role.CreatedBy);
        Assert.Empty(role.RolePermissions);
        Assert.Empty(role.UserRoles);
    }

    [Theory]
    [InlineData("", "Name", "Slug is required")]
    [InlineData("  ", "Name", "Slug is required")]
    [InlineData("slug", "", "Name is required")]
    [InlineData("slug", " ", "Name is required")]
    public void CreateSystem_WithoutSlugOrName_Throws(string slug, string name, string message)
    {
        var ex = Assert.Throws<DomainException>(
            () => Role.CreateSystem(slug, name, null, RoleScope.Platform, SentinelActors.System));

        Assert.Equal(message, ex.Message);
    }

    [Fact]
    public void Grant_AddsPermissionOnce()
    {
        var role = NewRole();
        var permission = NewPermission("read");

        Assert.True(role.Grant(permission, Granter, Now));
        Assert.False(role.Grant(permission, Granter, Now.AddDays(1)));

        var granted = Assert.Single(role.RolePermissions);
        Assert.Equal(role.Id, granted.RoleId);
        Assert.Equal(permission.Id, granted.PermissionId);
        Assert.Equal(Granter, granted.CreatedBy);
        Assert.Equal(Now, granted.CreatedAt);
    }

    [Fact]
    public void Grant_DifferentPermissions_AddsEach()
    {
        var role = NewRole();
        var read = NewPermission("read");
        var update = NewPermission("update");

        Assert.True(role.Grant(read, Granter, Now));
        Assert.True(role.Grant(update, Granter, Now));

        Assert.Equal(
            new[] { read.Id, update.Id }.Order(),
            role.RolePermissions.Select(rp => rp.PermissionId).Order());
    }

    [Fact]
    public void RevokeAllExcept_RemovesAndReturnsOtherGrants()
    {
        var role = NewRole();
        var keep = NewPermission("read");
        var drop = NewPermission("delete");
        role.Grant(keep, Granter, Now);
        role.Grant(drop, Granter, Now);

        var revoked = role.RevokeAllExcept(new HashSet<Guid> { keep.Id });

        Assert.Equal(drop.Id, Assert.Single(revoked).PermissionId);
        Assert.Equal(keep.Id, Assert.Single(role.RolePermissions).PermissionId);
    }

    [Fact]
    public void RevokeAllExcept_AllGrantsKept_RevokesNothing()
    {
        var role = NewRole();
        var read = NewPermission("read");
        role.Grant(read, Granter, Now);

        var revoked = role.RevokeAllExcept(new HashSet<Guid> { read.Id, Guid.NewGuid() });

        Assert.Empty(revoked);
        Assert.Single(role.RolePermissions);
    }

    [Fact]
    public void RevokeAllExcept_EmptySet_RevokesEverything()
    {
        var role = NewRole();
        role.Grant(NewPermission("read"), Granter, Now);
        role.Grant(NewPermission("update"), Granter, Now);

        var revoked = role.RevokeAllExcept(new HashSet<Guid>());

        Assert.Equal(2, revoked.Count);
        Assert.Empty(role.RolePermissions);
    }

    [Fact]
    public void Grant_AfterRevoke_GrantsAgain()
    {
        var role = NewRole();
        var read = NewPermission("read");
        role.Grant(read, Granter, Now);
        role.RevokeAllExcept(new HashSet<Guid>());

        Assert.True(role.Grant(read, Granter, Now));
        Assert.Single(role.RolePermissions);
    }
}
