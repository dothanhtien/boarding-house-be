using Microsoft.EntityFrameworkCore;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Repositories;

public class UserRepositoryIntegrationTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static async Task<User> AddUserAsync(AppDbContext context, string? email, string? phone = null)
    {
        var user = TestEntities.New<User>(new
        {
            Email = email, Phone = phone, PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System
        });
        context.Users.Add(user);
        await context.SaveChangesAsync();
        return user;
    }

    private static User NewUser(string email) =>
        TestEntities.New<User>(new { Email = email, PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });

    private static Role NewRole(string slug, bool isActive = true) =>
        TestEntities.New<Role>(new { Name = slug, Slug = slug, Scope = RoleScope.Platform, IsActive = isActive, CreatedBy = SentinelActors.System });

    private static UserRole Assign(User user, Role role) =>
        TestEntities.New<UserRole>(new { UserId = user.Id, RoleId = role.Id, CreatedBy = SentinelActors.System });

    [Fact]
    public async Task AddAsync_PersistsUser_WithSnakeCaseColumns()
    {
        await using var context = fixture.CreateContext();
        var repository = new UserRepository(context);

        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        await repository.AddAsync(user);
        await context.SaveChangesAsync();

        var emailFromDb = await context.Database
            .SqlQueryRaw<string>("SELECT email AS \"Value\" FROM users WHERE id = {0}", user.Id)
            .SingleAsync();

        Assert.Equal("user@test.com", emailFromDb);
    }

    [Fact]
    public async Task SaveChangesAsync_TwoUsersWithSamePhone_ThrowsDbUpdateException()
    {
        await using var context = fixture.CreateContext();
        context.Users.Add(TestEntities.New<User>(new { Email = "a@test.com", PasswordHash = "hashed-password", Phone = "0900000000", FullName = "A", CreatedBy = SentinelActors.System }));
        await context.SaveChangesAsync();

        await using var secondContext = fixture.CreateContext();
        secondContext.Users.Add(TestEntities.New<User>(new { Email = "b@test.com", PasswordHash = "hashed-password", Phone = "0900000000", FullName = "B", CreatedBy = SentinelActors.System }));

        await Assert.ThrowsAsync<DbUpdateException>(() => secondContext.SaveChangesAsync());
    }

    [Fact]
    public async Task SaveChangesAsync_TwoUsersWithNullPhone_Succeeds()
    {
        await using var context = fixture.CreateContext();
        context.Users.Add(TestEntities.New<User>(new { Email = "a@test.com", PasswordHash = "hashed-password", Phone = (string?)null, FullName = "A", CreatedBy = SentinelActors.System }));
        context.Users.Add(TestEntities.New<User>(new { Email = "b@test.com", PasswordHash = "hashed-password", Phone = (string?)null, FullName = "B", CreatedBy = SentinelActors.System }));

        await context.SaveChangesAsync();

        var count = await context.Users.CountAsync();
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task SaveChangesAsync_TwoUsersWithEmptyStringPhone_Succeeds()
    {
        await using var context = fixture.CreateContext();
        context.Users.Add(TestEntities.New<User>(new { Email = "a@test.com", PasswordHash = "hashed-password", Phone = "", FullName = "A", CreatedBy = SentinelActors.System }));
        context.Users.Add(TestEntities.New<User>(new { Email = "b@test.com", PasswordHash = "hashed-password", Phone = "", FullName = "B", CreatedBy = SentinelActors.System }));

        await context.SaveChangesAsync();

        var count = await context.Users.CountAsync();
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task Remove_SoftDeletesUser_PersistsDeletedAtInDb()
    {
        await using var context = fixture.CreateContext();
        var repository = new UserRepository(context);

        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        await repository.AddAsync(user);
        await context.SaveChangesAsync();

        repository.SoftDelete(user);
        await context.SaveChangesAsync();

        var deletedAt = await context.Database
            .SqlQueryRaw<DateTimeOffset?>("SELECT deleted_at AS \"Value\" FROM users WHERE id = {0}", user.Id)
            .SingleAsync();

        Assert.NotNull(deletedAt);
    }

    [Fact]
    public async Task GetByEmailAsync_DifferentCasing_ReturnsUser()
    {
        await using var context = fixture.CreateContext();
        var user = await AddUserAsync(context, "User@Test.com");

        var result = await new UserRepository(context).GetByEmailAsync("user@test.com");

        Assert.Equal(user.Id, result?.Id);
    }

    [Theory]
    [InlineData("taken@test.com", null, true)]
    [InlineData(null, "0900000000", true)]
    [InlineData("new@test.com", "0900000000", true)]
    [InlineData("new@test.com", "0911111111", false)]
    [InlineData(null, null, false)]
    public async Task ExistsByEmailOrPhoneAsync_MatchesEitherOne_IgnoringEmailCasing(string? email, string? phone, bool expected)
    {
        await using var context = fixture.CreateContext();
        await AddUserAsync(context, "Taken@Test.com", "0900000000");
        await AddUserAsync(context, email: null);

        Assert.Equal(expected, await new UserRepository(context).ExistsByEmailOrPhoneAsync(email, phone));
    }

    [Fact]
    public async Task ExistsExcludingUserAsync_IgnoresOnlyTheExcludedUser()
    {
        await using var context = fixture.CreateContext();
        var user = await AddUserAsync(context, "Taken@Test.com", "0900000000");
        var other = await AddUserAsync(context, "other@test.com", "0911111111");
        var repository = new UserRepository(context);

        Assert.True(await repository.ExistsByEmailExcludingUserAsync("taken@test.com", other.Id));
        Assert.False(await repository.ExistsByEmailExcludingUserAsync("taken@test.com", user.Id));
        Assert.True(await repository.ExistsByPhoneExcludingUserAsync("0900000000", other.Id));
        Assert.False(await repository.ExistsByPhoneExcludingUserAsync("0900000000", user.Id));
    }

    [Fact]
    public async Task SoftDeletedUser_IsNotFound_AndFreesItsEmailAndPhone()
    {
        await using var context = fixture.CreateContext();
        var user = await AddUserAsync(context, "gone@test.com", "0900000000");
        var repository = new UserRepository(context);

        repository.SoftDelete(user);
        await context.SaveChangesAsync();

        Assert.Null(await repository.GetByEmailAsync("gone@test.com"));
        Assert.False(await repository.ExistsByEmailOrPhoneAsync("gone@test.com", "0900000000"));
    }

    [Fact]
    public async Task GetByIdForUpdateAsync_UserTrackedBefore_ReturnsTheLockedRowValues()
    {
        await using var context = fixture.CreateContext();
        var user = User.Register(EmailAddress.Create("old@test.com"), null, "hash", "A", SentinelActors.System);
        context.Users.Add(user);
        await context.SaveChangesAsync();

        await using (var other = fixture.CreateContext())
        {
            var copy = await other.Users.SingleAsync(u => u.Id == user.Id);
            copy.ChangeEmail(EmailAddress.Create("new@test.com"));
            await other.SaveChangesAsync();
        }

        await using var transaction = await context.Database.BeginTransactionAsync();
        var locked = await new UserRepository(context).GetByIdForUpdateAsync(user.Id);

        Assert.Same(user, locked);
        Assert.Equal("new@test.com", locked!.Email);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LockedRead_WhileTheReleaseJobHoldsTheUser_WaitsForItAndReturnsNull(bool forShare)
    {
        await using var setup = fixture.CreateContext();
        var user = User.Register(EmailAddress.Create("a@test.com"), null, "hash", "A", SentinelActors.System);
        setup.Users.Add(user);
        await setup.SaveChangesAsync();

        await using var releasing = fixture.CreateContext();
        await using var release = await releasing.Database.BeginTransactionAsync();
        Assert.NotNull(await new UserRepository(releasing).GetByIdForUpdateAsync(user.Id));
        await releasing.Database.ExecuteSqlAsync($"UPDATE users SET deleted_at = now() WHERE id = {user.Id}");

        await using var writer = fixture.CreateContext();
        await using var write = await writer.Database.BeginTransactionAsync();
        var repository = new UserRepository(writer);
        var read = forShare ? repository.GetByIdForShareAsync(user.Id) : repository.GetByIdForUpdateAsync(user.Id);

        await Task.Delay(TimeSpan.FromMilliseconds(300));
        Assert.False(read.IsCompleted);

        await release.CommitAsync();

        Assert.Null(await read);
    }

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

        var result = await new UserRepository(context).GetActiveRoleIdsByUserIdAsync(user.Id);

        Assert.Equal(new[] { first.Id, second.Id }.Order(), result.Order());
    }

    [Fact]
    public async Task GetActiveRoleIdsByUserIdAsync_UserWithoutRoles_ReturnsEmpty()
    {
        await using var context = fixture.CreateContext();

        Assert.Empty(await new UserRepository(context).GetActiveRoleIdsByUserIdAsync(Guid.NewGuid()));
    }
}
