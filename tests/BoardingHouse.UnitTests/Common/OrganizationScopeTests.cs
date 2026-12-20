using BoardingHouse.Application.Common;
using BoardingHouse.Application.Exceptions;

namespace BoardingHouse.UnitTests.Common;

public class OrganizationScopeTests
{
    [Fact]
    public void Allows_Unrestricted_ReturnsTrueForAnyId()
    {
        var scope = new OrganizationScope { IsUnrestricted = true, OrganizationIds = new HashSet<Guid>() };

        Assert.True(scope.Allows(Guid.NewGuid()));
    }

    [Fact]
    public void Allows_RestrictedWithMatchingId_ReturnsTrue()
    {
        var organizationId = Guid.NewGuid();
        var scope = new OrganizationScope { IsUnrestricted = false, OrganizationIds = new HashSet<Guid> { organizationId } };

        Assert.True(scope.Allows(organizationId));
    }

    [Fact]
    public void Allows_RestrictedWithoutMatchingId_ReturnsFalse()
    {
        var scope = new OrganizationScope { IsUnrestricted = false, OrganizationIds = new HashSet<Guid> { Guid.NewGuid() } };

        Assert.False(scope.Allows(Guid.NewGuid()));
    }

    [Fact]
    public void EnsureAllows_MemberWithoutPermission_ThrowsForbidden()
    {
        var organizationId = Guid.NewGuid();
        var scope = new OrganizationScope
        {
            IsUnrestricted = false,
            OrganizationIds = new HashSet<Guid>(),
            MemberOrganizationIds = new HashSet<Guid> { organizationId }
        };

        Assert.Throws<AppForbiddenException>(() => scope.EnsureAllows(organizationId));
    }

    [Fact]
    public void EnsureAllows_NotMember_ThrowsNotFound()
    {
        var scope = new OrganizationScope
        {
            IsUnrestricted = false,
            OrganizationIds = new HashSet<Guid>(),
            MemberOrganizationIds = new HashSet<Guid> { Guid.NewGuid() }
        };

        Assert.Throws<AppNotFoundException>(() => scope.EnsureAllows(Guid.NewGuid()));
    }

    [Fact]
    public void None_IsRestrictedAndEmpty()
    {
        Assert.False(OrganizationScope.None.IsUnrestricted);
        Assert.Empty(OrganizationScope.None.OrganizationIds);
    }
}
