using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Entities;

namespace BoardingHouse.UnitTests.Entities;

public class PermissionTests
{
    [Fact]
    public void Create_SetsFieldsAndKey()
    {
        var permission = Permission.Create("user", "read", "Read users", SentinelActors.System);

        Assert.Equal("user", permission.Resource);
        Assert.Equal("read", permission.Action);
        Assert.Equal("Read users", permission.Description);
        Assert.Equal(SentinelActors.System, permission.CreatedBy);
        Assert.Equal("user:read", permission.Key);
        Assert.Empty(permission.RolePermissions);
    }

    [Theory]
    [InlineData("", "read")]
    [InlineData(" ", "read")]
    [InlineData("user", "")]
    [InlineData("user", "  ")]
    public void Create_WithoutResourceOrAction_Throws(string resource, string action)
    {
        var ex = Assert.Throws<DomainException>(() => Permission.Create(resource, action, null, SentinelActors.System));

        Assert.Equal("Resource and Action are required", ex.Message);
    }
}
