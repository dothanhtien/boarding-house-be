using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Application.Services.Security;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Jobs;

public class ReleaseUnverifiedAccountsJobTests(EmailVerificationApiFactory factory)
    : IClassFixture<EmailVerificationApiFactory>, IAsyncLifetime
{
    private const string Password = "password123";
    private static readonly TimeSpan PastRetention = TimeSpan.FromDays(8);

    private readonly HttpClient _client = factory.CreateClient();

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task RunAsync_UnverifiedPastRetention_ReleasesEmailAndPhoneForANewRegistration()
    {
        var user = await RegisterAsync("tenant@example.com", "0912345678");
        await MakeOlderAsync(user.Id, PastRetention);

        await RunJobAsync();

        Assert.NotNull((await FindAsync(user.Id))!.DeletedAt);
        Assert.Empty(await ListTokensAsync());

        var again = await _client.PostAsJsonAsync("/api/auth/register", RegisterRequest("tenant@example.com", "0912345678"));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Fact]
    public async Task RunAsync_UnverifiedWithinRetention_KeepsTheAccount()
    {
        var user = await RegisterAsync("tenant@example.com");
        await MakeOlderAsync(user.Id, TimeSpan.FromDays(6));

        await RunJobAsync();

        Assert.Null((await FindAsync(user.Id))!.DeletedAt);
        Assert.Single(await ListTokensAsync());
    }

    [Fact]
    public async Task RunAsync_UserLoggedInByPhone_KeepsTheAccount()
    {
        var user = await RegisterAsync("tenant@example.com", "0912345678");
        var login = await _client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Identifier = "0912345678", Password = Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        await MakeOlderAsync(user.Id, PastRetention);

        await RunJobAsync();

        Assert.Null((await FindAsync(user.Id))!.DeletedAt);
    }

    [Fact]
    public async Task RunAsync_UserWithARole_KeepsTheAccount()
    {
        var user = await RegisterAsync("tenant@example.com");
        await factory.GrantPlatformAdminRoleAsync(user.Id);
        await MakeOlderAsync(user.Id, PastRetention);

        await RunJobAsync();

        Assert.Null((await FindAsync(user.Id))!.DeletedAt);
    }

    [Fact]
    public async Task RunAsync_VerifiedOrNotRequiredToVerify_KeepsTheAccount()
    {
        var verified = await RegisterAsync("verified@example.com");
        var verify = await _client.PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest { Token = EmailVerificationApiFactory.TokenIn(factory.Email.Sent.Single()) });
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);

        Guid createdByStaff;
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            var user = User.Register(
                EmailAddress.Create("created-by-staff@example.com"), null, hasher.Hash(Password), "Created By Staff",
                SentinelActors.System);
            context.Users.Add(user);
            await context.SaveChangesAsync();
            createdByStaff = user.Id;
        }

        await MakeOlderAsync(verified.Id, PastRetention);
        await MakeOlderAsync(createdByStaff, PastRetention);

        await RunJobAsync();

        Assert.Null((await FindAsync(verified.Id))!.DeletedAt);
        Assert.Null((await FindAsync(createdByStaff))!.DeletedAt);
    }

    [Fact]
    public async Task RunAsync_EmailFixedByAnAdminWithinRetention_MailsTheNewAddressAndKeepsTheAccount()
    {
        var user = await RegisterAsync("typo@example.com");
        await MakeOlderAsync(user.Id, PastRetention);
        var admin = await AdminClientAsync();
        factory.Email.Reset();

        var update = await admin.PatchAsJsonAsync($"/api/users/{user.Id}", new UpdateUserRequest { Email = "fixed@example.com" });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        await factory.RunBackgroundJobsAsync();

        var mail = Assert.Single(factory.Email.Sent);
        Assert.Equal("fixed@example.com", mail.To);
        Assert.Equal(EmailVerificationTemplates.VerificationSubject, mail.Subject);

        await RunJobAsync();

        Assert.Null((await FindAsync(user.Id))!.DeletedAt);
        var verify = await _client.PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest { Token = EmailVerificationApiFactory.TokenIn(mail) });
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);
    }

    [Fact]
    public async Task RunAsync_ReleasedUser_IsDroppedFromTheUserCache()
    {
        var user = await RegisterAsync("tenant@example.com");
        await MakeOlderAsync(user.Id, PastRetention);
        using (var scope = factory.Services.CreateScope())
        {
            var cache = scope.ServiceProvider.GetRequiredService<IUserCache>();
            var found = await FindAsync(user.Id);
            await cache.GetOrLoadAsync(user.Id, _ => Task.FromResult<User?>(found));
        }

        await RunJobAsync();

        using (var scope = factory.Services.CreateScope())
        {
            Assert.Null(await scope.ServiceProvider.GetRequiredService<IUserCache>()
                .GetOrLoadAsync(user.Id, _ => Task.FromResult<User?>(null)));
        }
    }

    private static RegisterRequest RegisterRequest(string email, string? phone = null) => new()
    {
        Email = email,
        Phone = phone,
        Password = Password,
        PasswordConfirmation = Password,
        FullName = "Tenant"
    };

    private async Task<UserResponse> RegisterAsync(string email, string? phone = null)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register", RegisterRequest(email, phone));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await factory.RunBackgroundJobsAsync();
        return (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
    }

    private async Task<HttpClient> AdminClientAsync()
    {
        var admin = await RegisterAsync("admin@example.com", "0900000099");
        await factory.GrantPlatformAdminRoleAsync(admin.Id);

        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Identifier = "0900000099", Password = Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var accessToken = login.Headers.GetValues("Set-Cookie")
            .Single(h => h.StartsWith("accessToken=", StringComparison.Ordinal)).Split(';')[0]["accessToken=".Length..];
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private async Task RunJobAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ReleaseUnverifiedAccountsJob>().RunAsync();
    }

    private async Task MakeOlderAsync(Guid userId, TimeSpan age)
    {
        using var scope = factory.Services.CreateScope();
        var createdAt = DateTimeOffset.UtcNow - age;
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database
            .ExecuteSqlAsync($"UPDATE users SET created_at = {createdAt}, updated_at = CASE WHEN updated_at IS NULL THEN NULL ELSE {createdAt} END WHERE id = {userId}");
    }

    private async Task<User?> FindAsync(Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users
            .IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId);
    }

    private async Task<List<EmailVerificationToken>> ListTokensAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().EmailVerificationTokens.AsNoTracking().ToListAsync();
    }
}
