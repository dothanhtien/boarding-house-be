using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Application.Services.Security;
using BoardingHouse.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace BoardingHouse.Infrastructure.Persistence;

public static class DatabaseCommandHostExtensions
{
    /// <summary>
    /// Runs the one-off CLI commands that were passed (--migrate, --seed-rbac, --seed-admin), always in that order, so
    /// a deploy can run "--migrate --seed-rbac" in one process. Returns true when at least one command ran and the
    /// process should exit without starting the web host. A failing command throws: Program.cs logs it and exits with 1.
    /// Must not start the host: ValidateOnStart (e.g. Cloudinary credentials) must not run for these commands.
    /// </summary>
    public static async Task<bool> TryRunCliCommandAsync(this IHost host, string[] args)
    {
        var handled = false;

        if (args.Contains("--migrate"))
        {
            await MigrateAsync(host);
            handled = true;
        }

        if (args.Contains("--seed-rbac"))
        {
            await SeedRbacAsync(host);
            handled = true;
        }

        if (args.Contains("--seed-admin"))
        {
            await SeedAdminAsync(host);
            handled = true;
        }

        return handled;
    }

    public static async Task ApplyDevelopmentDatabaseSetupAsync(this IHost host)
    {
        if (!host.Services.GetRequiredService<IHostEnvironment>().IsDevelopment())
        {
            return;
        }

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rolePermissionCache = scope.ServiceProvider.GetRequiredService<IRolePermissionCache>();
        await db.Database.MigrateAsync();
        await RbacSeeder.SeedAsync(db, rolePermissionCache);
    }

    private static async Task MigrateAsync(IHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        Log.Information("Migration completed");
    }

    private static async Task SeedRbacAsync(IHost host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rolePermissionCache = scope.ServiceProvider.GetRequiredService<IRolePermissionCache>();
        await RbacSeeder.SeedAsync(db, rolePermissionCache);
        Log.Information("RBAC seed completed");
    }

    private static async Task SeedAdminAsync(IHost host)
    {
        var configuration = host.Services.GetRequiredService<IConfiguration>();
        var adminEmail = configuration["ADMIN_EMAIL"];
        var adminPassword = configuration["ADMIN_PASSWORD"];
        var adminFullName = configuration["ADMIN_FULLNAME"] ?? "Platform Admin";

        if (string.IsNullOrWhiteSpace(adminEmail) || string.IsNullOrWhiteSpace(adminPassword))
        {
            throw new InvalidOperationException(
                "--seed-admin requires ADMIN_EMAIL and ADMIN_PASSWORD environment variables to be set");
        }

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        await AdminSeeder.SeedAsync(db, passwordHasher, adminEmail, adminPassword, adminFullName);
        Log.Information("Platform admin seed completed");
    }
}
