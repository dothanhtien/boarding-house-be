using BoardingHouse.UnitTests.Common;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.UnitTests.Repositories;

public class RefreshTokenRepositoryTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new AppDbContext(options);
    }

    private static User NewUser(string email) => TestEntities.New<User>(new
    {
        Email = email,
        PasswordHash = "hashed-password",
        FullName = "Test User",
        CreatedBy = SentinelActors.System
    });

    [Fact]
    public async Task GetActiveSuccessorsAsync_ReturnsTheActiveReplacementAndReissuesOnly()
    {
        using var context = CreateContext();
        var user = NewUser("user@test.com");
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var now = DateTimeOffset.UtcNow;
        var token = TestRefreshTokens.New(user.Id, "rotated");
        var replacement = token.RotateTo("replacement", now.AddDays(7), null, null, now);
        var reissued = token.Reissue("reissued", now.AddDays(7), null, null, now);
        var endedReissue = token.Reissue("ended", now.AddDays(7), null, null, now);
        endedReissue.Revoke(RevokedReason.Logout, now);
        context.RefreshTokens.AddRange(token, replacement, reissued, endedReissue, TestRefreshTokens.New(user.Id, "unrelated"));
        await context.SaveChangesAsync();

        var result = await new RefreshTokenRepository(context).GetActiveSuccessorsAsync(token);

        Assert.Equal(new[] { replacement.Id, reissued.Id }.Order(), result.Select(t => t.Id).Order());
    }

    [Fact]
    public async Task GetActiveByUserIdAsync_ReturnsOnlyNonRevokedNonExpiredTokensForUser()
    {
        using var context = CreateContext();
        var user = NewUser("user@test.com");
        var otherUser = NewUser("other@test.com");
        context.Users.AddRange(user, otherUser);

        var active = TestRefreshTokens.New(user.Id, "active", expiresAt: DateTimeOffset.UtcNow.AddDays(1));
        var revoked = TestRefreshTokens.New(user.Id, "revoked", expiresAt: DateTimeOffset.UtcNow.AddDays(1), revokedAt: DateTimeOffset.UtcNow.AddMinutes(-1));
        var expired = TestRefreshTokens.New(user.Id, "expired", expiresAt: DateTimeOffset.UtcNow.AddDays(-1));
        var otherUsersToken = TestRefreshTokens.New(otherUser.Id, "other-user", expiresAt: DateTimeOffset.UtcNow.AddDays(1));

        context.RefreshTokens.AddRange(active, revoked, expired, otherUsersToken);
        await context.SaveChangesAsync();

        var repository = new RefreshTokenRepository(context);
        var result = await repository.GetActiveByUserIdAsync(user.Id);

        Assert.Single(result);
        Assert.Equal(active.Id, result[0].Id);
    }

    [Fact]
    public async Task AddAsync_NewToken_PersistsToDatabase()
    {
        using var context = CreateContext();
        var repository = new RefreshTokenRepository(context);
        var user = NewUser("user@test.com");
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var token = TestRefreshTokens.New(user.Id, "new-hash", expiresAt: DateTimeOffset.UtcNow.AddDays(1));

        await repository.AddAsync(token);
        await context.SaveChangesAsync();

        var result = await context.RefreshTokens.FirstOrDefaultAsync(t => t.Id == token.Id);
        Assert.NotNull(result);
    }
}
