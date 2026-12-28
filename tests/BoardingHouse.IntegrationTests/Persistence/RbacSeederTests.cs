using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using Microsoft.EntityFrameworkCore;
using BoardingHouse.Api.Authorization;
using BoardingHouse.Infrastructure.Persistence.Seed;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Persistence;

public class RbacSeederTests(PostgresContainerFixture fixture) : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SeedAsync_RunTwice_DoesNotDuplicatePermissionsOrRoles()
    {
        await using var context = fixture.CreateContext();

        await RbacSeeder.SeedAsync(context);
        var permissionCountAfterFirstRun = await context.Permissions.CountAsync();
        var roleCountAfterFirstRun = await context.Roles.CountAsync();

        await RbacSeeder.SeedAsync(context);
        var permissionCountAfterSecondRun = await context.Permissions.CountAsync();
        var roleCountAfterSecondRun = await context.Roles.CountAsync();

        Assert.Equal(permissionCountAfterFirstRun, permissionCountAfterSecondRun);
        Assert.Equal(roleCountAfterFirstRun, roleCountAfterSecondRun);
    }

    [Fact]
    public async Task SeedAsync_CreatesPlatformAdmin_WithAllPermissions()
    {
        await using var context = fixture.CreateContext();

        await RbacSeeder.SeedAsync(context);

        var admin = await context.Roles
            .Include(r => r.RolePermissions)
            .ThenInclude(rp => rp.Permission)
            .SingleAsync(r => r.Slug == "platform_admin");

        Assert.True(admin.IsSystem);
        Assert.Equal(RoleScope.Platform, admin.Scope);
        var grants = admin.RolePermissions.Select(rp => (rp.Permission!.Resource, rp.Permission!.Action)).ToHashSet();

        var allPermissions = (await context.Permissions
            .Select(p => new ValueTuple<string, string>(p.Resource, p.Action))
            .ToListAsync()).ToHashSet();

        Assert.Equal(allPermissions, grants);
    }

    // A permission no role can hold would lock everyone out of its endpoint
    [Fact]
    public async Task SeedAsync_CreatesEveryPermissionTheEndpointsRequire()
    {
        await using var context = fixture.CreateContext();
        await RbacSeeder.SeedAsync(context);
        var seeded = (await context.Permissions.ToListAsync()).Select(p => $"{p.Resource}:{p.Action}").ToHashSet();

        var required = typeof(RequirePermissionAttribute).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(ControllerBase)))
            .SelectMany(t => t.GetMethods().SelectMany(m => m.GetCustomAttributes<AuthorizeAttribute>())
                .Concat(t.GetCustomAttributes<AuthorizeAttribute>()))
            .Where(a => a.Policy is not null)
            .Select(a => a.Policy!.Replace("organization-scoped:", ""))
            .ToHashSet();

        Assert.NotEmpty(required);
        Assert.Empty(required.Except(seeded));
    }

    [Fact]
    public async Task SeedAsync_CreatesPlatformStaff_WithPlatformScope()
    {
        await using var context = fixture.CreateContext();

        await RbacSeeder.SeedAsync(context);

        var staff = await context.Roles.SingleAsync(r => r.Slug == "platform_staff");

        Assert.True(staff.IsSystem);
        Assert.Equal(RoleScope.Platform, staff.Scope);
    }

    [Fact]
    public async Task SeedAsync_CreatesTheFourPaymentPermissions()
    {
        await using var context = fixture.CreateContext();

        await RbacSeeder.SeedAsync(context);

        var actions = await context.Permissions
            .Where(p => p.Resource == "payment")
            .Select(p => p.Action)
            .OrderBy(a => a)
            .ToListAsync();
        Assert.Equal(["confirm", "create", "read", "void"], actions);
    }

    // void stays with organization admins: staff record and confirm, platform staff only reads
    [Theory]
    [InlineData("platform_admin", new[] { "confirm", "create", "read", "void" })]
    [InlineData("platform_staff", new[] { "read" })]
    [InlineData("organization_admin", new[] { "confirm", "create", "read", "void" })]
    [InlineData("organization_staff", new[] { "confirm", "create", "read" })]
    public async Task SeedAsync_GrantsPaymentPermissionsPerRole(string roleSlug, string[] expectedActions)
    {
        await using var context = fixture.CreateContext();

        await RbacSeeder.SeedAsync(context);

        var actions = await context.RolePermissions
            .Where(rp => rp.Role!.Slug == roleSlug && rp.Permission!.Resource == "payment")
            .Select(rp => rp.Permission!.Action)
            .OrderBy(a => a)
            .ToListAsync();
        Assert.Equal(expectedActions, actions);
    }

    // Only organization admins change the member list; staff only see it
    [Theory]
    [InlineData("platform_admin", new[] { "create", "delete", "read", "update" })]
    [InlineData("platform_staff", new[] { "read" })]
    [InlineData("organization_admin", new[] { "create", "delete", "read", "update" })]
    [InlineData("organization_staff", new[] { "read" })]
    public async Task SeedAsync_GrantsOrganizationMemberPermissionsPerRole(string roleSlug, string[] expectedActions)
    {
        await using var context = fixture.CreateContext();

        await RbacSeeder.SeedAsync(context);

        var actions = await context.RolePermissions
            .Where(rp => rp.Role!.Slug == roleSlug && rp.Permission!.Resource == "organization-member")
            .Select(rp => rp.Permission!.Action)
            .OrderBy(a => a)
            .ToListAsync();
        Assert.Equal(expectedActions, actions);
    }

    [Fact]
    public async Task SeedAsync_RunOnSeparateContexts_StillIdempotent()
    {
        int permissionCountAfterFirstRun, roleCountAfterFirstRun;
        await using (var firstRun = fixture.CreateContext())
        {
            await RbacSeeder.SeedAsync(firstRun);
            permissionCountAfterFirstRun = await firstRun.Permissions.CountAsync();
            roleCountAfterFirstRun = await firstRun.Roles.CountAsync();
        }

        await using var secondRun = fixture.CreateContext();
        await RbacSeeder.SeedAsync(secondRun);

        var permissionCountAfterSecondRun = await secondRun.Permissions.CountAsync();
        var roleCountAfterSecondRun = await secondRun.Roles.CountAsync();
        Assert.Equal(permissionCountAfterFirstRun, permissionCountAfterSecondRun);
        Assert.Equal(roleCountAfterFirstRun, roleCountAfterSecondRun);
    }

    [Fact]
    public async Task SeedAsync_PermissionGrantedOutsideRoleSeeds_RevokesFromRole_ButKeepsPermissionDefinition()
    {
        await using var context = fixture.CreateContext();

        await RbacSeeder.SeedAsync(context);

        var staff = await context.Roles.FirstAsync(r => r.Slug == "platform_staff");
        var userCreate = await context.Permissions.SingleAsync(p => p.Resource == "user" && p.Action == "create");
        context.RolePermissions.Add(new RolePermission(staff.Id, userCreate.Id, SentinelActors.System, DateTimeOffset.UtcNow));
        await context.SaveChangesAsync();

        await RbacSeeder.SeedAsync(context);

        var after = await context.Roles.Include(r => r.RolePermissions)
            .FirstAsync(r => r.Slug == "platform_staff");
        Assert.DoesNotContain(after.RolePermissions, rp => rp.PermissionId == userCreate.Id);
        Assert.True(await context.Permissions.AnyAsync(p => p.Id == userCreate.Id));
    }

    [Fact]
    public async Task SeedAsync_PermissionNotInPermissionSeeds_DeletesPermission_AndCascadesRolePermission()
    {
        await using var context = fixture.CreateContext();

        await RbacSeeder.SeedAsync(context);
        var staff = await context.Roles.FirstAsync(r => r.Slug == "platform_staff");

        var stray = TestEntities.New<Permission>(new { Resource = "stray", Action = "test", CreatedBy = SentinelActors.System });
        context.Permissions.Add(stray);
        await context.SaveChangesAsync();
        context.RolePermissions.Add(new RolePermission(staff.Id, stray.Id, SentinelActors.System, DateTimeOffset.UtcNow));
        await context.SaveChangesAsync();

        await RbacSeeder.SeedAsync(context);

        Assert.False(await context.Permissions.AnyAsync(p => p.Id == stray.Id));
        Assert.False(await context.RolePermissions.AnyAsync(rp => rp.PermissionId == stray.Id));
    }

    [Fact]
    public async Task SeedAsync_SeededGrantRemovedOutsideSeeder_GrantsItAgain()
    {
        await using (var seedContext = fixture.CreateContext())
        {
            await RbacSeeder.SeedAsync(seedContext);
        }

        await using var context = fixture.CreateContext();
        var staff = await context.Roles.SingleAsync(r => r.Slug == "platform_staff");
        var removed = await context.RolePermissions.Where(rp => rp.RoleId == staff.Id).Select(rp => rp.PermissionId).FirstAsync();
        await context.RolePermissions.Where(rp => rp.RoleId == staff.Id && rp.PermissionId == removed).ExecuteDeleteAsync();
        var grantCount = await context.RolePermissions.CountAsync(rp => rp.RoleId == staff.Id);

        await RbacSeeder.SeedAsync(context);

        Assert.True(await context.RolePermissions.AnyAsync(rp => rp.RoleId == staff.Id && rp.PermissionId == removed));
        Assert.Equal(grantCount + 1, await context.RolePermissions.CountAsync(rp => rp.RoleId == staff.Id));
    }
}
