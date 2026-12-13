using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Infrastructure.Queries;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Queries;

public class UserQueriesIntegrationTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task GetAsync_UserWithSeveralPlatformRoles_PrefersPlatformAdmin()
    {
        var staffRole = NewRole(RoleSlugs.PlatformStaff, "Platform staff", RoleScope.Platform);
        var adminRole = NewRole(RoleSlugs.PlatformAdmin, "Platform admin", RoleScope.Platform);
        var user = NewUser("user@test.com", staffRole);

        await using (var context = fixture.CreateContext())
        {
            context.Roles.AddRange(staffRole, adminRole);
            context.Users.Add(user);
            context.UserRoles.Add(UserRole.Create(user.Id, adminRole, SentinelActors.System));
            await context.SaveChangesAsync();
        }

        var response = await GetAsync(user.Id);

        Assert.NotNull(response);
        Assert.Equal(adminRole.Id, response.PlatformRole?.Id);
        Assert.Equal(RoleSlugs.PlatformAdmin, response.PlatformRole?.Slug);
        Assert.Equal("Platform admin", response.PlatformRole?.Name);
    }

    [Fact]
    public async Task GetAsync_MapsOrganizationsByNameWithTheirRoleAndTheAvatarUrl()
    {
        var ownerRole = NewRole(RoleSlugs.OrganizationAdmin, "Organization admin", RoleScope.Organization);
        var staffRole = NewRole(RoleSlugs.OrganizationStaff, "Organization staff", RoleScope.Organization);
        var user = NewUser("user@test.com");
        var beta = NewOrganization("Beta", user.Id, ownerRole);
        var otherOwner = NewUser("owner@test.com");
        var alpha = NewOrganization("Alpha", otherOwner.Id, ownerRole);
        alpha.AddMember(user.Id, staffRole, SentinelActors.System);
        var avatar = MediaAsset.Uploaded(
            null, "avatar.png", StorageProvider.Cloudinary, "users/avatar", "https://cdn/avatar.png", "image/png", 10, user.Id);
        avatar.AssignTo(MediaAssetEntityType.UserAvatar, user.Id);

        await using (var context = fixture.CreateContext())
        {
            context.Roles.AddRange(ownerRole, staffRole);
            context.Users.AddRange(user, otherOwner);
            context.Organizations.AddRange(beta, alpha);
            context.MediaAssets.Add(avatar);
            await context.SaveChangesAsync();
        }

        var response = await GetAsync(user.Id);

        Assert.NotNull(response);
        Assert.Null(response.PlatformRole);
        Assert.Equal("https://storage.test/users/avatar", response.AvatarUrl);
        Assert.Collection(
            response.Organizations,
            o =>
            {
                Assert.Equal(alpha.Id, o.OrganizationId);
                Assert.Equal("Alpha", o.OrganizationName);
                Assert.Equal(staffRole.Id, o.RoleId);
                Assert.Equal(RoleSlugs.OrganizationStaff, o.RoleSlug);
                Assert.Equal("Organization staff", o.RoleName);
            },
            o =>
            {
                Assert.Equal(beta.Id, o.OrganizationId);
                Assert.Equal(RoleSlugs.OrganizationAdmin, o.RoleSlug);
            });
    }

    [Fact]
    public async Task GetAsync_UserWithoutRolesMembershipsOrAvatar_LeavesThemEmpty()
    {
        var user = NewUser("user@test.com");
        await InsertAsync(user);

        var response = await GetAsync(user.Id);

        Assert.NotNull(response);
        Assert.Equal("user@test.com", response.Email);
        Assert.Equal("Test User", response.FullName);
        Assert.Null(response.PlatformRole);
        Assert.Null(response.AvatarUrl);
        Assert.Empty(response.Organizations);
        Assert.Empty(response.TenantOrganizations);
    }

    [Fact]
    public async Task GetAsync_UnknownOrSoftDeletedUser_ReturnsNull()
    {
        var user = NewUser("user@test.com");
        await InsertAsync(user);

        await using (var context = fixture.CreateContext())
        {
            await context.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.DeletedAt, DateTimeOffset.UtcNow)
                .SetProperty(u => u.DeletedBy, SentinelActors.System));
        }

        Assert.Null(await GetAsync(user.Id));
        Assert.Null(await GetAsync(Guid.NewGuid()));
    }

    private async Task<Application.DTOs.Users.UserResponse?> GetAsync(Guid id)
    {
        await using var context = fixture.CreateContext();
        return await new UserQueries(context, new FakeStorageProvider()).GetAsync(id, Today);
    }

    private async Task InsertAsync(User user)
    {
        await using var context = fixture.CreateContext();
        context.Users.Add(user);
        await context.SaveChangesAsync();
    }

    private static User NewUser(string email, Role? platformRole = null) =>
        User.Register(EmailAddress.Create(email), null, "hash", "Test User", SentinelActors.System, platformRole);

    private static Role NewRole(string slug, string name, RoleScope scope) =>
        Role.CreateSystem(slug, name, null, scope, SentinelActors.System);

    private static Organization NewOrganization(string name, Guid ownerUserId, Role ownerRole) =>
        Organization.Create(
            new OrganizationDetails(name, null, null, null, null, null, null, null, IsActive: true),
            ownerUserId,
            ownerRole,
            SentinelActors.System);
}
