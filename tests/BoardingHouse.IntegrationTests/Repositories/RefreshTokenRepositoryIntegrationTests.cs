using Microsoft.EntityFrameworkCore;
using BoardingHouse.Infrastructure.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Repositories;

public class RefreshTokenRepositoryIntegrationTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static User NewUser(string email = "user@test.com") =>
        TestEntities.New<User>(new { Email = email, PasswordHash = "hashed-password", FullName = "Test User", CreatedBy = SentinelActors.System });

    private static RefreshToken NewToken(Guid userId, string tokenHash, DateTimeOffset? expiresAt = null, DateTimeOffset? revokedAt = null)
    {
        var token = RefreshToken.Issue(
            userId, tokenHash, expiresAt ?? DateTimeOffset.UtcNow.AddDays(7), ipAddress: null, userAgent: null,
            DateTimeOffset.UtcNow);
        if (revokedAt is { } at)
        {
            token.Revoke(RevokedReason.Logout, at);
        }

        return token;
    }

    [Fact]
    public async Task GetActiveSuccessorsAsync_ReturnsTheActiveReplacementAndReissuesOnly()
    {
        await using var context = fixture.CreateContext();
        var user = NewUser();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var now = DateTimeOffset.UtcNow;
        var token = NewToken(user.Id, "rotated");
        var replacement = token.RotateTo("replacement", now.AddDays(7), null, null, now);
        var reissued = token.Reissue("reissued", now.AddDays(7), null, null, now);
        var endedReissue = token.Reissue("ended", now.AddDays(7), null, null, now);
        endedReissue.Revoke(RevokedReason.Logout, now);
        context.RefreshTokens.AddRange(token, replacement, reissued, endedReissue, NewToken(user.Id, "unrelated"));
        await context.SaveChangesAsync();

        var result = await new RefreshTokenRepository(context).GetActiveSuccessorsAsync(token);

        Assert.Equal(new[] { replacement.Id, reissued.Id }.Order(), result.Select(t => t.Id).Order());
    }

    [Fact]
    public async Task GetActiveByUserIdAsync_ExcludesRevokedTokens()
    {
        await using var context = fixture.CreateContext();
        var user = NewUser();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var repository = new RefreshTokenRepository(context);
        await repository.AddAsync(NewToken(user.Id, "active-hash"));
        await repository.AddAsync(NewToken(user.Id, "revoked-hash", revokedAt: DateTimeOffset.UtcNow));
        await context.SaveChangesAsync();

        var result = await repository.GetActiveByUserIdAsync(user.Id);

        Assert.Single(result);
        Assert.Equal("active-hash", result[0].TokenHash);
    }

    [Fact]
    public async Task GetActiveByUserIdAsync_ExcludesExpiredTokens()
    {
        await using var context = fixture.CreateContext();
        var user = NewUser();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var repository = new RefreshTokenRepository(context);
        await repository.AddAsync(NewToken(user.Id, "active-hash"));
        await repository.AddAsync(NewToken(user.Id, "expired-hash", expiresAt: DateTimeOffset.UtcNow.AddDays(-1)));
        await context.SaveChangesAsync();

        var result = await repository.GetActiveByUserIdAsync(user.Id);

        Assert.Single(result);
        Assert.Equal("active-hash", result[0].TokenHash);
    }

    [Fact]
    public async Task GetActiveByUserIdAsync_ExcludesOtherUsersTokens()
    {
        await using var context = fixture.CreateContext();
        var user = NewUser("a@test.com");
        var otherUser = NewUser("b@test.com");
        context.Users.AddRange(user, otherUser);
        await context.SaveChangesAsync();

        var repository = new RefreshTokenRepository(context);
        await repository.AddAsync(NewToken(user.Id, "user-hash"));
        await repository.AddAsync(NewToken(otherUser.Id, "other-user-hash"));
        await context.SaveChangesAsync();

        var result = await repository.GetActiveByUserIdAsync(user.Id);

        Assert.Single(result);
        Assert.Equal("user-hash", result[0].TokenHash);
    }

    [Fact]
    public async Task GetActiveByUserIdAsync_NoActiveTokens_ReturnsEmptyList()
    {
        await using var context = fixture.CreateContext();
        var user = NewUser();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var repository = new RefreshTokenRepository(context);

        var result = await repository.GetActiveByUserIdAsync(user.Id);

        Assert.Empty(result);
    }

    [Fact]
    public async Task AddAsync_PersistsRefreshTokenWithSnakeCaseColumns()
    {
        await using var context = fixture.CreateContext();
        var user = NewUser();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var repository = new RefreshTokenRepository(context);
        var token = NewToken(user.Id, "persisted-hash");
        await repository.AddAsync(token);
        await context.SaveChangesAsync();

        var tokenHashFromDb = await context.Database
            .SqlQueryRaw<string>("SELECT token_hash AS \"Value\" FROM refresh_tokens WHERE id = {0}", token.Id)
            .SingleAsync();

        Assert.Equal("persisted-hash", tokenHashFromDb);
    }

    [Fact]
    public async Task RevokedReason_PersistsAndReadsBackCorrectly()
    {
        await using var context = fixture.CreateContext();
        var user = NewUser();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var repository = new RefreshTokenRepository(context);
        var token = NewToken(user.Id, "reused-hash");
        token.Revoke(RevokedReason.Suspicious, DateTimeOffset.UtcNow);
        await repository.AddAsync(token);
        await context.SaveChangesAsync();

        await using var freshContext = fixture.CreateContext();
        var reloaded = await freshContext.Set<RefreshToken>().SingleAsync(t => t.Id == token.Id);

        Assert.Equal(RevokedReason.Suspicious, reloaded.RevokedReason);
    }
}
