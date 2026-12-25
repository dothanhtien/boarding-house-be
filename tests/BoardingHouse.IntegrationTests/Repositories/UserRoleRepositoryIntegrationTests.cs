using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Infrastructure.Repositories;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Repositories;

public class UserRoleRepositoryIntegrationTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static User NewUser(string email) =>
        TestEntities.New<User>(new { Email = email, PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });

    private static Role NewRole(string slug, bool isActive = true) =>
        TestEntities.New<Role>(new { Name = slug, Slug = slug, Scope = RoleScope.Platform, IsActive = isActive, CreatedBy = SentinelActors.System });

    private static UserRole Assign(User user, Role role) =>
        TestEntities.New<UserRole>(new { UserId = user.Id, RoleId = role.Id, CreatedBy = SentinelActors.System });

    [Fact]
    public async Task GetActiveRoleIdsByUserIdAsync_SkipsInactiveRemovedAndOtherUsersRoles()
    {
        await using var context = fixture.CreateContext();
        var (user, otherUser) = (NewUser("user@test.com"), NewUser("other@test.com"));
        var (first, second) = (NewRole("first"), NewRole("second"));
        var (inactive, removed, othersRole) = (NewRole("inactive", isActive: false), NewRole("removed"), NewRole("others"));
        var removedAssignment = Assign(user, removed);
        context.AddRange(user, otherUser, first, second, inactive, removed, othersRole);
        context.AddRange(
            Assign(user, first), Assign(user, second), Assign(user, inactive), removedAssignment, Assign(otherUser, othersRole));
        await context.SaveChangesAsync();
        context.UserRoles.Remove(removedAssignment);
        await context.SaveChangesAsync();

        var result = await new UserRoleRepository(context).GetActiveRoleIdsByUserIdAsync(user.Id);

        Assert.Equal(new[] { first.Id, second.Id }.Order(), result.Order());
    }

    [Fact]
    public async Task GetActiveRoleIdsByUserIdAsync_UserWithoutRoles_ReturnsEmpty()
    {
        await using var context = fixture.CreateContext();

        Assert.Empty(await new UserRoleRepository(context).GetActiveRoleIdsByUserIdAsync(Guid.NewGuid()));
    }
}
