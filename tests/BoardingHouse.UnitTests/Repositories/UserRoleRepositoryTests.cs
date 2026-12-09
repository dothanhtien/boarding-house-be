using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Interceptors;
using BoardingHouse.Infrastructure.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Entities;
using BoardingHouse.Domain.Entities.Enums;
using BoardingHouse.Api.Common.CurrentUser;
using BoardingHouse.UnitTests.Common;

namespace BoardingHouse.UnitTests.Repositories;

public class UserRoleRepositoryTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(new AuditableEntitySaveChangesInterceptor(
                new CurrentUserAccessor(),
                NullLogger<AuditableEntitySaveChangesInterceptor>.Instance))
            .Options;

        return new AppDbContext(options);
    }

    [Fact]
    public async Task GetActiveRoleIdsByUserIdAsync_ActiveRole_ReturnsRoleId()
    {
        using var context = CreateContext();
        var userId = Guid.NewGuid();
        var role = TestEntities.New<Role>(new { Name = "Admin", Slug = "admin", Scope = RoleScope.Platform, IsActive = true, CreatedBy = SentinelActors.System });
        context.Roles.Add(role);
        context.UserRoles.Add(TestEntities.New<UserRole>(new { UserId = userId, Role = role, CreatedBy = SentinelActors.System }));
        await context.SaveChangesAsync();

        var repository = new UserRoleRepository(context);
        var result = await repository.GetActiveRoleIdsByUserIdAsync(userId);

        Assert.Equal([role.Id], result);
    }

    [Fact]
    public async Task GetActiveRoleIdsByUserIdAsync_InactiveRole_ReturnsEmpty()
    {
        using var context = CreateContext();
        var userId = Guid.NewGuid();
        var role = TestEntities.New<Role>(new { Name = "Disabled", Slug = "disabled", Scope = RoleScope.Platform, IsActive = false, CreatedBy = SentinelActors.System });
        context.Roles.Add(role);
        context.UserRoles.Add(TestEntities.New<UserRole>(new { UserId = userId, Role = role, CreatedBy = SentinelActors.System }));
        await context.SaveChangesAsync();

        var repository = new UserRoleRepository(context);
        var result = await repository.GetActiveRoleIdsByUserIdAsync(userId);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetActiveRoleIdsByUserIdAsync_UserRoleSoftDeleted_ReturnsEmpty()
    {
        using var context = CreateContext();
        var userId = Guid.NewGuid();
        var role = TestEntities.New<Role>(new { Name = "Admin", Slug = "admin", Scope = RoleScope.Platform, IsActive = true, CreatedBy = SentinelActors.System });
        context.Roles.Add(role);
        var userRole = TestEntities.New<UserRole>(new { UserId = userId, Role = role, CreatedBy = SentinelActors.System });
        context.UserRoles.Add(userRole);
        await context.SaveChangesAsync();

        context.UserRoles.Remove(userRole);
        await context.SaveChangesAsync();

        var repository = new UserRoleRepository(context);

        var result = await repository.GetActiveRoleIdsByUserIdAsync(userId);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetActiveRoleIdsByUserIdAsync_UserWithNoRoles_ReturnsEmpty()
    {
        using var context = CreateContext();
        var repository = new UserRoleRepository(context);

        var result = await repository.GetActiveRoleIdsByUserIdAsync(Guid.NewGuid());

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetActiveRoleIdsByUserIdAsync_MultipleActiveRoles_ReturnsDistinctRoleIds()
    {
        using var context = CreateContext();
        var userId = Guid.NewGuid();
        var roleA = TestEntities.New<Role>(new { Name = "Role A", Slug = "role-a", Scope = RoleScope.Platform, IsActive = true, CreatedBy = SentinelActors.System });
        var roleB = TestEntities.New<Role>(new { Name = "Role B", Slug = "role-b", Scope = RoleScope.Platform, IsActive = true, CreatedBy = SentinelActors.System });
        context.Roles.AddRange(roleA, roleB);
        context.UserRoles.AddRange(
            TestEntities.New<UserRole>(new { UserId = userId, Role = roleA, CreatedBy = SentinelActors.System }),
            TestEntities.New<UserRole>(new { UserId = userId, Role = roleB, CreatedBy = SentinelActors.System }));
        await context.SaveChangesAsync();

        var repository = new UserRoleRepository(context);
        var result = await repository.GetActiveRoleIdsByUserIdAsync(userId);

        Assert.Equal(2, result.Count);
        Assert.Contains(roleA.Id, result);
        Assert.Contains(roleB.Id, result);
    }
}
