using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BoardingHouse.IntegrationTests.Fixtures;

// Accounts go through the real register / login endpoints; roles and memberships are written to the database directly
internal static class TestAuth
{
    public const string Password = "password123";
    public const string AdminEmail = "actor@test.com";

    public static string GetAccessToken(this HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie")
            .Single(h => h.StartsWith("accessToken=", StringComparison.Ordinal))
            .Split(';')[0]["accessToken=".Length..];

    public static async Task<(Guid UserId, string Email)> RegisterAsync(
        this HttpClient client, string fullName, string? email = null, string? phone = null)
    {
        email ??= $"user-{Guid.NewGuid():N}@test.com";
        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = email,
            Phone = phone ?? $"09{Random.Shared.Next(10000000, 99999999)}",
            Password = Password,
            PasswordConfirmation = Password,
            FullName = fullName
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return ((await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!.Id, email);
    }

    // The client sends the user's access token from now on
    public static async Task LoginAsync(this HttpClient client, string identifier)
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/login", new LoginRequest { Identifier = identifier, Password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", response.GetAccessToken());
    }

    public static async Task<(Guid UserId, string Email)> RegisterUserAsync(
        this WebApplicationFactory<Program> factory, string fullName)
    {
        using var client = factory.CreateClient();
        return await client.RegisterAsync(fullName);
    }

    // Sends the request while a deletion of the user holds the row lock, then lets that deletion commit
    public static async Task<HttpResponseMessage> SendWhileUserIsDeletedAsync(
        this WebApplicationFactory<Program> factory, Guid userId, Func<Task<HttpResponseMessage>> send)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var deletion = await context.Database.BeginTransactionAsync();
        await context.Database.ExecuteSqlAsync($"UPDATE users SET deleted_at = now() WHERE id = {userId}");

        var request = send();
        await Task.WhenAny(request, Task.Delay(TimeSpan.FromMilliseconds(500)));
        Assert.False(request.IsCompleted, "The request did not wait for the deletion of the user");

        await deletion.CommitAsync();
        return await request;
    }

    public static async Task<(HttpClient Client, Guid UserId)> RegisterAndLoginAsync(
        this WebApplicationFactory<Program> factory, string fullName)
    {
        var client = factory.CreateClient();
        var (userId, email) = await client.RegisterAsync(fullName);
        await client.LoginAsync(email);
        return (client, userId);
    }

    // Once per test: the admin has a fixed email and phone
    public static async Task<Guid> LoginAsPlatformAdminAsync(this PostgresApiFactory factory, HttpClient client)
    {
        var (userId, email) = await client.RegisterAsync("Actor User", AdminEmail, "0900000099");
        await factory.GrantPlatformAdminRoleAsync(userId);
        await client.LoginAsync(email);
        return userId;
    }

    public static async Task<HttpClient> CreatePlatformStaffClientAsync(this WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        var (userId, email) = await client.RegisterAsync("Platform Staff");

        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await RbacSeeder.SeedAsync(context);

            var role = await context.Roles.SingleAsync(r => r.Slug == RoleSlugs.PlatformStaff);
            context.UserRoles.Add(UserRole.Create(userId, role, SentinelActors.System));
            await context.SaveChangesAsync();
        }

        await client.LoginAsync(email);
        return client;
    }

    public static async Task AddOrganizationMemberAsync(
        this WebApplicationFactory<Program> factory, Guid organizationId, Guid userId, string roleSlug)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await RbacSeeder.SeedAsync(context);

        var role = await context.Roles.SingleAsync(r => r.Slug == roleSlug);
        context.OrganizationMembers.Add(OrganizationMember.Create(organizationId, userId, role, SentinelActors.System));
        await context.SaveChangesAsync();
    }

    public static async Task<HttpClient> CreateOrganizationMemberClientAsync(
        this WebApplicationFactory<Program> factory, Guid organizationId, string roleSlug = RoleSlugs.OrganizationStaff)
    {
        var client = factory.CreateClient();
        var (userId, email) = await client.RegisterAsync("Organization Member");
        await factory.AddOrganizationMemberAsync(organizationId, userId, roleSlug);
        await client.LoginAsync(email);
        return client;
    }

    // A member of a new organization, which owns nothing the test created
    public static async Task<(HttpClient Client, Guid OrganizationId)> CreateOtherOrganizationMemberClientAsync(
        this WebApplicationFactory<Program> factory, string roleSlug = RoleSlugs.OrganizationAdmin)
    {
        var organization = TestEntities.New<Organization>(
            new { Name = $"Other Org {Guid.NewGuid()}", CreatedBy = SentinelActors.System });
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.Organizations.Add(organization);
            await context.SaveChangesAsync();
        }

        return (await factory.CreateOrganizationMemberClientAsync(organization.Id, roleSlug), organization.Id);
    }
}
