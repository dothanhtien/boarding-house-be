using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Controllers;

public class EmailVerificationIntegrationTests(EmailVerificationApiFactory factory)
    : IClassFixture<EmailVerificationApiFactory>, IAsyncLifetime
{
    private const string Password = "password123";
    private readonly HttpClient _client = factory.CreateClient();

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Register_WithEmail_SendsOneLinkAndRefusesEmailLoginUntilVerified()
    {
        var user = await RegisterAsync("tenant@example.com");

        Assert.True(user.AwaitingEmailVerification);
        Assert.Null(user.EmailVerifiedAt);
        var mail = Assert.Single(factory.Email.Sent);
        Assert.Equal("tenant@example.com", mail.To);
        Assert.Equal(EmailVerificationTemplates.VerificationSubject, mail.Subject);
        Assert.Contains($"{EmailVerificationApiFactory.LinkUrl}?token=", mail.HtmlBody);

        var login = await LoginAsync("tenant@example.com");

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        var problem = await ProblemAsync(login);
        Assert.Equal(AuthService.EmailNotVerifiedMessage, problem.GetProperty("title").GetString());
        Assert.Equal("email_not_verified", problem.GetProperty("errorCode").GetString());
        Assert.False(login.Headers.Contains("Set-Cookie"));

        var delivery = Assert.Single(await ListDeliveriesAsync());
        Assert.Equal(MessageKind.EmailVerification, delivery.Kind);
        Assert.Equal(user.Id, delivery.UserId);
    }

    [Fact]
    public async Task Login_WrongPasswordWhileUnverified_SaysNothingAboutVerification()
    {
        await RegisterAsync("tenant@example.com");

        var login = await _client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Identifier = "tenant@example.com", Password = "wrong-password" });

        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.False((await ProblemAsync(login)).TryGetProperty("errorCode", out _));
    }

    [Fact]
    public async Task VerifyEmail_WithTheLink_LetsTheUserLogInAndCannotBeReused()
    {
        await RegisterAsync("tenant@example.com");
        var token = EmailVerificationApiFactory.TokenIn(factory.Email.Sent.Single());

        var verify = await VerifyAsync(token);

        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);
        Assert.False(verify.Headers.Contains("Set-Cookie"));

        var login = await LoginAsync("tenant@example.com");
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var me = (await login.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
        Assert.NotNull(me.EmailVerifiedAt);
        Assert.False(me.AwaitingEmailVerification);

        var again = await VerifyAsync(token);
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal(EmailVerificationService.InvalidLinkMessage, (await ProblemAsync(again)).GetProperty("title").GetString());
        Assert.Empty(await ListTokensAsync());
    }

    [Fact]
    public async Task VerifyEmail_ExpiredLink_IsRefused()
    {
        await RegisterAsync("tenant@example.com");
        var token = EmailVerificationApiFactory.TokenIn(factory.Email.Sent.Single());
        await ExpireTokensAsync();

        var verify = await VerifyAsync(token);

        Assert.Equal(HttpStatusCode.BadRequest, verify.StatusCode);
        Assert.Equal(EmailVerificationService.InvalidLinkMessage, (await ProblemAsync(verify)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task VerifyEmail_MadeUpToken_IsRefusedWithTheSameMessage()
    {
        var verify = await VerifyAsync(VerificationTokens.Generate().Token);

        Assert.Equal(HttpStatusCode.BadRequest, verify.StatusCode);
        Assert.Equal(EmailVerificationService.InvalidLinkMessage, (await ProblemAsync(verify)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task VerifyEmail_AfterTheEmailChanged_IsRefused()
    {
        var user = await RegisterAsync("tenant@example.com");
        var token = EmailVerificationApiFactory.TokenIn(factory.Email.Sent.Single());
        await ChangeEmailAsync(user.Id, "someone-else@example.com");

        var verify = await VerifyAsync(token);

        Assert.Equal(HttpStatusCode.BadRequest, verify.StatusCode);
    }

    [Fact]
    public async Task Resend_SendsANewLinkFromABackgroundJobAndRetiresTheOldOne()
    {
        await using var host = await factory.WithCooldownAsync(EmailVerificationApiFactory.ShortCooldown);
        var client = host.CreateClient();
        await client.PostAsJsonAsync("/api/auth/register", RegisterRequest("tenant@example.com"));
        await factory.BackgroundJobs.RunPendingAsync(host.Services);
        var oldToken = EmailVerificationApiFactory.TokenIn(factory.Email.Sent.Single());
        await Task.Delay(EmailVerificationApiFactory.PastShortCooldown);

        var resend = await client.PostAsJsonAsync("/api/auth/verify-email/resend",
            new ResendVerificationEmailRequest { Email = "tenant@example.com" });

        Assert.Equal(HttpStatusCode.NoContent, resend.StatusCode);
        Assert.Single(factory.Email.Sent);
        Assert.Equal(1, factory.BackgroundJobs.PendingCount);

        await factory.BackgroundJobs.RunPendingAsync(host.Services);

        Assert.Equal(2, factory.Email.Sent.Count);
        var newToken = EmailVerificationApiFactory.TokenIn(factory.Email.Sent.Last());
        Assert.Equal(HttpStatusCode.BadRequest, (await VerifyAsync(oldToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await VerifyAsync(newToken)).StatusCode);
    }

    [Fact]
    public async Task Resend_UnknownOrVerifiedEmail_AnswersTheSameAndSendsNothing()
    {
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = User.Register(
                EmailAddress.Create("verified@example.com"), null, "hash", "Verified", SentinelActors.SelfRegistration,
                requireEmailVerification: true);
            user.VerifyEmail(DateTimeOffset.UtcNow);
            context.Users.Add(user);
            await context.SaveChangesAsync();
        }

        var unknown = await ResendAsync("nobody@example.com");
        var verified = await ResendAsync("verified@example.com");
        await factory.RunBackgroundJobsAsync();

        Assert.Equal(HttpStatusCode.NoContent, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, verified.StatusCode);
        Assert.Empty(factory.Email.Sent);
        Assert.Empty(await ListTokensAsync());
    }

    [Fact]
    public async Task Resend_UserCreatedByStaff_SendsAConfirmationLink()
    {
        await AddUserAsync("staff-entered@example.com", requireEmailVerification: false);

        await ResendAsync("staff-entered@example.com");
        await factory.RunBackgroundJobsAsync();

        var mail = Assert.Single(factory.Email.Sent);
        Assert.Equal(EmailVerificationTemplates.ConfirmationSubject, mail.Subject);
        Assert.Equal(HttpStatusCode.NoContent, (await VerifyAsync(EmailVerificationApiFactory.TokenIn(mail))).StatusCode);
    }

    [Fact]
    public async Task Resend_EmailChangedBeforeTheJobRuns_SendsNothing()
    {
        var userId = await AddUserAsync("old@example.com", requireEmailVerification: true);

        await ResendAsync("old@example.com");
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database
                .ExecuteSqlAsync($"UPDATE users SET email = 'new@example.com' WHERE id = {userId}");
        }
        await factory.RunBackgroundJobsAsync();

        Assert.Empty(factory.Email.Sent);
        Assert.Empty(await ListTokensAsync());
    }

    private async Task<Guid> AddUserAsync(string email, bool requireEmailVerification)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = User.Register(
            EmailAddress.Create(email), null, "hash", "User", SentinelActors.SelfRegistration, requireEmailVerification: requireEmailVerification);
        context.Users.Add(user);
        await context.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task Resend_RightAfterRegistering_IsRateLimitedForAMinute()
    {
        await RegisterAsync("tenant@example.com");

        var tooSoon = await ResendAsync("tenant@example.com");

        Assert.Equal(HttpStatusCode.TooManyRequests, tooSoon.StatusCode);
        var retryAfter = int.Parse(tooSoon.Headers.GetValues("Retry-After").Single());
        Assert.InRange(retryAfter, 55, 60);
        var problem = await ProblemAsync(tooSoon);
        Assert.Equal(EmailVerificationService.TooManyEmailsMessage, problem.GetProperty("title").GetString());
        Assert.Equal("rate_limited", problem.GetProperty("errorCode").GetString());
        Assert.Equal(retryAfter, problem.GetProperty("retryAfterSeconds").GetInt32());
    }

    [Fact]
    public async Task Resend_AfterTheCooldown_IsAccepted()
    {
        await using var host = await factory.WithCooldownAsync(EmailVerificationApiFactory.ShortCooldown);
        var client = host.CreateClient();
        await client.PostAsJsonAsync("/api/auth/register", RegisterRequest("tenant@example.com"));
        var request = new ResendVerificationEmailRequest { Email = "tenant@example.com" };

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/auth/verify-email/resend", request)).StatusCode);
        await Task.Delay(EmailVerificationApiFactory.PastShortCooldown);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/auth/verify-email/resend", request)).StatusCode);
    }

    [Fact]
    public async Task Resend_PastFiveMailsADay_IsRateLimitedWhetherTheEmailHasAnAccountOrNot()
    {
        await using var host = await factory.WithCooldownAsync(TimeSpan.FromMilliseconds(1));
        var client = host.CreateClient();
        await client.PostAsJsonAsync("/api/auth/register", RegisterRequest("tenant@example.com"));

        var registered = new List<HttpStatusCode>();
        var unknown = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
        {
            await Task.Delay(10);
            registered.Add((await client.PostAsJsonAsync("/api/auth/verify-email/resend",
                new ResendVerificationEmailRequest { Email = "tenant@example.com" })).StatusCode);
            unknown.Add((await client.PostAsJsonAsync("/api/auth/verify-email/resend",
                new ResendVerificationEmailRequest { Email = "nobody@example.com" })).StatusCode);
        }

        Assert.Equal([.. Enumerable.Repeat(HttpStatusCode.NoContent, 4), HttpStatusCode.TooManyRequests], registered);
        Assert.Equal([.. Enumerable.Repeat(HttpStatusCode.NoContent, 5)], unknown);
        await Task.Delay(10);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/auth/verify-email/resend",
            new ResendVerificationEmailRequest { Email = "nobody@example.com" })).StatusCode);
    }

    [Fact]
    public async Task Resend_PastTwentyFromOneIp_IsRateLimitedAndRegistrationThenSendsNoMail()
    {
        await using var host = await factory.WithTrustedProxyAsync();
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TrustedProxy.RemoteIpHeader, "203.0.113.7");

        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/auth/verify-email/resend",
                new ResendVerificationEmailRequest { Email = $"nobody{i}@example.com" })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/auth/verify-email/resend",
            new ResendVerificationEmailRequest { Email = "nobody20@example.com" })).StatusCode);

        var register = await client.PostAsJsonAsync("/api/auth/register", RegisterRequest("tenant@example.com"));
        await factory.BackgroundJobs.RunPendingAsync(host.Services);

        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
        Assert.Empty(factory.Email.Sent);
    }

    [Fact]
    public async Task Register_PhoneOnly_CanLogInAtOnce()
    {
        var register = await _client.PostAsJsonAsync("/api/auth/register",
            RegisterRequest(null) with { Phone = "0912345678" });
        var user = (await register.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;

        var login = await _client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Identifier = "0912345678", Password = Password });
        await factory.RunBackgroundJobsAsync();

        Assert.False(user.AwaitingEmailVerification);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Empty(factory.Email.Sent);
    }

    [Fact]
    public async Task Login_UserNotRequiredToVerify_IsNotBlocked()
    {
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<BoardingHouse.Application.Services.Security.IPasswordHasher>();
            context.Users.Add(User.Register(
                EmailAddress.Create("created-by-admin@example.com"), null, hasher.Hash(Password), "Created By Admin",
                SentinelActors.System));
            await context.SaveChangesAsync();
        }

        var login = await LoginAsync("created-by-admin@example.com");

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task DryRun_LinkReadFromTheMessageLog_Verifies()
    {
        await using var dryRun = await factory.WithWebHostBuilderAsync(b => b.UseSetting("Email:Mode", "DryRun"));
        var client = dryRun.CreateClient();

        await client.PostAsJsonAsync("/api/auth/register", RegisterRequest("tenant@example.com"));
        await factory.BackgroundJobs.RunPendingAsync(dryRun.Services);

        Assert.Empty(factory.Email.Sent);
        var delivery = Assert.Single(await ListDeliveriesAsync());
        Assert.Equal(MessageDeliveryStatus.Simulated, delivery.Status);
        var verify = await client.PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest { Token = EmailVerificationApiFactory.TokenIn(delivery.Body) });
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);
    }

    private static RegisterRequest RegisterRequest(string? email) => new()
    {
        Email = email,
        Password = Password,
        PasswordConfirmation = Password,
        FullName = "Tenant"
    };

    [Fact]
    public async Task ResetPassword_WhileUnverified_VerifiesTheEmailAndLetsTheUserLogIn()
    {
        await RegisterAsync("tenant@example.com");
        factory.Email.Reset();
        await _client.PostAsJsonAsync("/api/auth/password/forgot", new ForgotPasswordRequest { Email = "tenant@example.com" });
        await factory.RunBackgroundJobsAsync();
        var token = Regex.Match(factory.Email.Sent.Single().HtmlBody, @"reset-password\?token=([A-Za-z0-9_-]{43})").Groups[1].Value;

        var reset = await _client.PostAsJsonAsync("/api/auth/password/reset", new ResetPasswordRequest
        {
            Token = token, Password = "new-password456", PasswordConfirmation = "new-password456"
        });

        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        var login = await _client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Identifier = "tenant@example.com", Password = "new-password456" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.False((await login.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!.AwaitingEmailVerification);
    }

    private async Task<UserResponse> RegisterAsync(string email)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register", RegisterRequest(email));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await factory.RunBackgroundJobsAsync();
        return (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
    }

    private Task<HttpResponseMessage> LoginAsync(string identifier) =>
        _client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Identifier = identifier, Password = Password });

    private Task<HttpResponseMessage> VerifyAsync(string token) =>
        _client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest { Token = token });

    private Task<HttpResponseMessage> ResendAsync(string email) =>
        _client.PostAsJsonAsync("/api/auth/verify-email/resend", new ResendVerificationEmailRequest { Email = email });

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>());

    private async Task<List<MessageDelivery>> ListDeliveriesAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().MessageDeliveries.AsNoTracking().ToListAsync();
    }

    private async Task<List<EmailVerificationToken>> ListTokensAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().EmailVerificationTokens.AsNoTracking().ToListAsync();
    }

    private async Task ExpireTokensAsync()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var token in await context.EmailVerificationTokens.ToListAsync())
        {
            TestEntities.Set(token, new { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) });
        }

        await context.SaveChangesAsync();
    }

    private async Task ChangeEmailAsync(Guid userId, string email)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await context.Users.SingleAsync(u => u.Id == userId);
        user.ChangeEmail(EmailAddress.Create(email));
        await context.SaveChangesAsync();
    }
}
