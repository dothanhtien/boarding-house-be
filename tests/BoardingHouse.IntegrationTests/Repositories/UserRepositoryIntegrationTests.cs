using Microsoft.EntityFrameworkCore;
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
}
