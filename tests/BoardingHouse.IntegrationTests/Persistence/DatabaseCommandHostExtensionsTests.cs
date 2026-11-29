using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Application.Services.Security;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Services.Security;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BoardingHouse.IntegrationTests.Persistence;

public class DatabaseCommandHostExtensionsTests(PostgresContainerFixture fixture)
    : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private const string AdminEmail = "admin@test.com";
    private const string AdminPassword = "password123";

    public Task InitializeAsync() => fixture.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task TryRunCliCommandAsync_MigrateAndSeedRbac_RunsBoth()
    {
        using var host = BuildHost();

        Assert.True(await host.TryRunCliCommandAsync(["--migrate", "--seed-rbac"]));

        await using var context = fixture.CreateContext();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.True(await context.Roles.AnyAsync(r => r.Slug == "platform_admin"));
    }

    [Fact]
    public async Task TryRunCliCommandAsync_SeedAdminPassedBeforeSeedRbac_SeedsRbacFirst()
    {
        using var host = BuildHost(new() { ["ADMIN_EMAIL"] = AdminEmail, ["ADMIN_PASSWORD"] = AdminPassword });

        // AdminSeeder needs the platform_admin role: this only works if --seed-rbac runs first, whatever the args order.
        Assert.True(await host.TryRunCliCommandAsync(["--seed-admin", "--seed-rbac"]));

        await using var context = fixture.CreateContext();
        var admin = await context.Users.SingleAsync(u => u.Email == AdminEmail);
        Assert.True(await context.UserRoles
            .AnyAsync(ur => ur.UserId == admin.Id && ur.Role!.Slug == "platform_admin"));
    }

    [Fact]
    public async Task TryRunCliCommandAsync_LaterCommandFails_Throws()
    {
        using var host = BuildHost();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => host.TryRunCliCommandAsync(["--seed-rbac", "--seed-admin"]));

        // Each command commits on its own: a deploy that retries finds the RBAC seed already applied (it is idempotent).
        await using var context = fixture.CreateContext();
        Assert.True(await context.Roles.AnyAsync(r => r.Slug == "platform_admin"));
    }

    private IHost BuildHost(Dictionary<string, string?>? settings = null) =>
        new HostBuilder()
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(settings ?? []))
            .ConfigureServices(services =>
            {
                services.AddScoped(_ => fixture.CreateContext());
                services.AddSingleton<IRolePermissionCache, NoOpRolePermissionCache>();
                services.AddSingleton<IPasswordHasher>(new BcryptPasswordHasher(workFactor: 4));
            })
            .Build();

    private sealed class NoOpRolePermissionCache : IRolePermissionCache
    {
        public Task<List<(string Resource, string Action)>?> GetAsync(Guid roleId, CancellationToken cancellationToken = default) =>
            Task.FromResult<List<(string Resource, string Action)>?>(null);

        public Task SetAsync(Guid roleId, List<(string Resource, string Action)> permissions, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task InvalidateAsync(Guid roleId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
