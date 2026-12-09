using BoardingHouse.UnitTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Interceptors;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Entities;
using BoardingHouse.Domain.Entities.Enums;
using BoardingHouse.Api.Common.CurrentUser;

namespace BoardingHouse.UnitTests.Persistence;

public class AuditableEntitySaveChangesInterceptorTests
{
    private static AppDbContext CreateContext(
        User? currentUser = null,
        ILogger<AuditableEntitySaveChangesInterceptor>? logger = null,
        bool isSystemActor = false)
    {
        var currentUserAccessor = new CurrentUserAccessor { User = currentUser, IsSystemActor = isSystemActor };
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(new AuditableEntitySaveChangesInterceptor(
                currentUserAccessor,
                logger ?? NullLogger<AuditableEntitySaveChangesInterceptor>.Instance))
            .Options;

        return new AppDbContext(options);
    }

    [Fact]
    public async Task SaveChangesAsync_NewEntity_SetsCreatedAt()
    {
        using var context = CreateContext();
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });

        context.Users.Add(user);
        await context.SaveChangesAsync();

        Assert.True(user.CreatedAt > DateTimeOffset.MinValue);
        Assert.Null(user.UpdatedAt);
    }

    [Fact]
    public async Task SaveChangesAsync_NewEntityWithoutCreatedBy_WithCurrentUser_SetsCreatedBy()
    {
        var actor = TestEntities.New<User>(new { Email = "actor@test.com", PasswordHash = "hashed-password", FullName = "Actor" });
        using var context = CreateContext(actor);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User" });

        context.Users.Add(user);
        await context.SaveChangesAsync();

        Assert.Equal(actor.Id, user.CreatedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_NewEntityWithoutCreatedBy_SystemActorWithoutUser_SetsCreatedByToSystem()
    {
        using var context = CreateContext(isSystemActor: true);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User" });

        context.Users.Add(user);
        await context.SaveChangesAsync();

        Assert.Equal(SentinelActors.System, user.CreatedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_NewEntityWithExplicitCreatedBy_DoesNotOverwrite()
    {
        var actor = TestEntities.New<User>(new { Email = "actor@test.com", PasswordHash = "hashed-password", FullName = "Actor" });
        using var context = CreateContext(actor);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });

        context.Users.Add(user);
        await context.SaveChangesAsync();

        Assert.Equal(SentinelActors.System, user.CreatedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_NewEntityWithoutCreatedBy_WithoutActor_Throws()
    {
        using var context = CreateContext();
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User" });

        context.Users.Add(user);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        Assert.Contains(nameof(User), ex.Message);
    }

    [Fact]
    public async Task SaveChangesAsync_ModifiedEntity_SetsUpdatedAt_KeepsCreatedAt()
    {
        using var context = CreateContext();
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();
        var createdAt = user.CreatedAt;

        user.Rename("Updated Name");
        context.Users.Update(user);
        await context.SaveChangesAsync();

        Assert.Equal(createdAt, user.CreatedAt);
        Assert.NotNull(user.UpdatedAt);
    }

    [Fact]
    public async Task SaveChangesAsync_ModifiedEntity_WithCurrentUser_SetsUpdatedBy()
    {
        var actor = TestEntities.New<User>(new { Email = "actor@test.com", PasswordHash = "hashed-password", FullName = "Actor", CreatedBy = SentinelActors.System });
        using var context = CreateContext(actor);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();

        user.Rename("Updated Name");
        context.Users.Update(user);
        await context.SaveChangesAsync();

        Assert.Equal(actor.Id, user.UpdatedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_ModifiedEntity_SystemActorWithoutUser_SetsUpdatedByToSystem()
    {
        using var context = CreateContext(isSystemActor: true);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();

        user.Rename("Updated Name");
        context.Users.Update(user);
        await context.SaveChangesAsync();

        Assert.Equal(SentinelActors.System, user.UpdatedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_ModifiedEntity_SystemActorWithUser_SetsUpdatedByToSystem()
    {
        var actor = TestEntities.New<User>(new { Email = "actor@test.com", PasswordHash = "hashed-password", FullName = "Actor", CreatedBy = SentinelActors.System });
        using var context = CreateContext(actor, isSystemActor: true);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();

        user.Rename("Updated Name");
        context.Users.Update(user);
        await context.SaveChangesAsync();

        Assert.Equal(SentinelActors.System, user.UpdatedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_UpdateAuditableOnlyEntity_SetsUpdatedAtAndUpdatedByOnlyWhenModified()
    {
        var actor = TestEntities.New<User>(new { Email = "actor@test.com", PasswordHash = "hashed-password", FullName = "Actor", CreatedBy = SentinelActors.System });
        using var context = CreateContext(actor);
        var history = new RoomAssetConditionHistory(
            Guid.NewGuid(), oldCondition: null, AssetCondition.Good, note: null, photos: [], actor.Id, DateTimeOffset.UtcNow);
        context.RoomAssetConditionHistories.Add(history);
        await context.SaveChangesAsync();

        Assert.Null(history.UpdatedAt);
        Assert.Null(history.UpdatedBy);

        history.Update(note: "Fixed note", removeMediaIds: [], addedPhotos: [], actor.Id, DateTimeOffset.UtcNow);
        await context.SaveChangesAsync();

        Assert.NotNull(history.UpdatedAt);
        Assert.Equal(actor.Id, history.UpdatedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_ModifiedEntity_WithoutCurrentUser_LeavesUpdatedByNull()
    {
        using var context = CreateContext();
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();

        user.Rename("Updated Name");
        context.Users.Update(user);
        await context.SaveChangesAsync();

        Assert.Null(user.UpdatedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_ModifiedEntity_WithExplicitUpdatedBy_DoesNotOverwrite()
    {
        var actor = TestEntities.New<User>(new { Email = "actor@test.com", PasswordHash = "hashed-password", FullName = "Actor", CreatedBy = SentinelActors.System });
        using var context = CreateContext(actor);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var explicitActorId = Guid.NewGuid();
        user.Rename("Updated Name");
        TestEntities.Set(user, new { UpdatedBy = (Guid?)explicitActorId });
        context.Users.Update(user);
        await context.SaveChangesAsync();

        Assert.Equal(explicitActorId, user.UpdatedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_ModifiedEntity_WithoutCurrentUser_LogsWarning()
    {
        var logger = new Mock<ILogger<AuditableEntitySaveChangesInterceptor>>();
        using var context = CreateContext(logger: logger.Object);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();

        user.Rename("Updated Name");
        context.Users.Update(user);
        await context.SaveChangesAsync();

        logger.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                null,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task SaveChangesAsync_ModifiedEntity_WithCurrentUser_DoesNotLogWarning()
    {
        var actor = TestEntities.New<User>(new { Email = "actor@test.com", PasswordHash = "hashed-password", FullName = "Actor", CreatedBy = SentinelActors.System });
        var logger = new Mock<ILogger<AuditableEntitySaveChangesInterceptor>>();
        using var context = CreateContext(actor, logger.Object);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();

        user.Rename("Updated Name");
        context.Users.Update(user);
        await context.SaveChangesAsync();

        logger.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                null,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Never);
    }

    [Fact]
    public async Task SaveChangesAsync_DeletedEntity_WithCurrentUser_SetsDeletedAtAndDeletedBy()
    {
        var actor = TestEntities.New<User>(new { Email = "actor@test.com", PasswordHash = "hashed-password", FullName = "Actor", CreatedBy = SentinelActors.System });
        using var context = CreateContext(actor);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();

        context.Users.Remove(user);
        await context.SaveChangesAsync();

        Assert.NotNull(user.DeletedAt);
        Assert.Equal(actor.Id, user.DeletedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_DeletedEntity_WithoutCurrentUser_LeavesDeletedByNull()
    {
        using var context = CreateContext();
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();

        context.Users.Remove(user);
        await context.SaveChangesAsync();

        Assert.NotNull(user.DeletedAt);
        Assert.Null(user.DeletedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_DeletedEntity_WithExplicitDeletedBy_DoesNotOverwrite()
    {
        var actor = TestEntities.New<User>(new { Email = "actor@test.com", PasswordHash = "hashed-password", FullName = "Actor", CreatedBy = SentinelActors.System });
        using var context = CreateContext(actor);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var explicitActorId = Guid.NewGuid();
        TestEntities.Set(user, new { DeletedBy = (Guid?)explicitActorId });
        context.Users.Remove(user);
        await context.SaveChangesAsync();

        Assert.Equal(explicitActorId, user.DeletedBy);
    }

    [Fact]
    public async Task SaveChangesAsync_DeletedEntity_WithoutCurrentUser_LogsWarning()
    {
        var logger = new Mock<ILogger<AuditableEntitySaveChangesInterceptor>>();
        using var context = CreateContext(logger: logger.Object);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();

        context.Users.Remove(user);
        await context.SaveChangesAsync();

        logger.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                null,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task SaveChangesAsync_DeletedEntity_WithCurrentUser_DoesNotLogWarning()
    {
        var actor = TestEntities.New<User>(new { Email = "actor@test.com", PasswordHash = "hashed-password", FullName = "Actor", CreatedBy = SentinelActors.System });
        var logger = new Mock<ILogger<AuditableEntitySaveChangesInterceptor>>();
        using var context = CreateContext(actor, logger.Object);
        var user = TestEntities.New<User>(new { Email = "user@test.com", PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });
        context.Users.Add(user);
        await context.SaveChangesAsync();

        context.Users.Remove(user);
        await context.SaveChangesAsync();

        logger.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                null,
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Never);
    }
}
