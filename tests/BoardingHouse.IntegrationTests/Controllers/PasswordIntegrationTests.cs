using System.Net;
using System.Net.Http.Headers;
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
using BoardingHouse.Application.Services.PasswordReset;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Controllers;

public partial class PasswordIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Password = "password123";
    private const string NewPassword = "new-password456";
    private readonly HttpClient _client = factory.CreateClient();

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ChangePassword_RightCurrentPassword_KeepsThisSessionAndEndsTheOthers()
    {
        var userId = await RegisterAsync("user@test.com");
        var other = await LoginAsync("user@test.com", Password);
        var mine = await LoginAsync("user@test.com", Password);

        var response = await _client.SendAsync(ChangePassword(mine.AccessToken, Password, NewPassword));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var newAccessToken = Cookie(response, "accessToken");
        var newRefreshToken = Cookie(response, "refreshToken");

        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Me(newAccessToken))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(Refresh(newRefreshToken))).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(Me(other.AccessToken))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(Me(mine.AccessToken))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(Refresh(other.RefreshToken))).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await TryLoginAsync("user@test.com", Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync("user@test.com", NewPassword)).StatusCode);

        var revoked = await ListRefreshTokensAsync(userId);
        Assert.Contains(revoked, t => t.RevokedReason == RevokedReason.PasswordChanged);
    }

    [Fact]
    public async Task ChangePassword_ThenTheOtherDeviceRefreshes_IsRefusedAndKeepsTheNewSession()
    {
        await RegisterAsync("user@test.com");
        var other = await LoginAsync("user@test.com", Password);
        var mine = await LoginAsync("user@test.com", Password);

        var response = await _client.SendAsync(ChangePassword(mine.AccessToken, Password, NewPassword));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(Refresh(other.RefreshToken))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Me(Cookie(response, "accessToken")))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(Refresh(Cookie(response, "refreshToken")))).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_RightAfterARefresh_ThenALateCopyOfTheOldToken_KeepsTheNewSession()
    {
        await RegisterAsync("user@test.com");
        var session = await LoginAsync("user@test.com", Password);
        var refreshed = await _client.SendAsync(Refresh(session.RefreshToken));
        var change = await _client.SendAsync(ChangePassword(Cookie(refreshed, "accessToken"), Password, NewPassword));
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(Refresh(session.RefreshToken))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(Refresh(Cookie(change, "refreshToken")))).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_WrongCurrentPassword_Returns400OnTheFieldAndKeepsThePassword()
    {
        await RegisterAsync("user@test.com");
        var session = await LoginAsync("user@test.com", Password);

        var response = await _client.SendAsync(ChangePassword(session.AccessToken, "wrong-password", NewPassword));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(AuthService.WrongCurrentPasswordMessage,
            problem.GetProperty("errors").GetProperty("currentPassword")[0].GetString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(Me(session.AccessToken))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync("user@test.com", Password)).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_FiveWrongCurrentPasswords_IsRateLimited()
    {
        await RegisterAsync("user@test.com");
        var session = await LoginAsync("user@test.com", Password);
        for (var i = 0; i < 5; i++)
        {
            await _client.SendAsync(ChangePassword(session.AccessToken, "wrong-password", NewPassword));
        }

        var response = await _client.SendAsync(ChangePassword(session.AccessToken, Password, NewPassword));

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_Anonymous_Returns401()
    {
        var response = await _client.PutAsJsonAsync("/api/auth/me/password", new ChangePasswordRequest
        {
            CurrentPassword = Password, NewPassword = NewPassword, NewPasswordConfirmation = NewPassword
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Forgot_KnownEmail_MailsALinkFromABackgroundJob()
    {
        var userId = await RegisterAsync("user@test.com");

        var response = await ForgotAsync("user@test.com");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(factory.Email.Sent);
        await factory.RunBackgroundJobsAsync();

        var mail = Assert.Single(factory.Email.Sent);
        Assert.Equal(("user@test.com", PasswordResetTemplates.Subject), (mail.To, mail.Subject));
        var delivery = Assert.Single(await ListDeliveriesAsync());
        Assert.Equal((MessageKind.PasswordReset, (Guid?)userId), (delivery.Kind, delivery.UserId));
        Assert.Equal(mail.HtmlBody, delivery.Body);
    }

    [Fact]
    public async Task Forgot_UnknownOrInactiveEmail_AnswersTheSameAndSendsNothing()
    {
        await RegisterAsync("inactive@test.com");
        await DeactivateAsync("inactive@test.com");

        Assert.Equal(HttpStatusCode.NoContent, (await ForgotAsync("nobody@test.com")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ForgotAsync("inactive@test.com")).StatusCode);
        await factory.RunBackgroundJobsAsync();

        Assert.Empty(factory.Email.Sent);
    }

    [Fact]
    public async Task Forgot_AgainWithinAMinute_IsRateLimitedWhetherTheEmailHasAnAccountOrNot()
    {
        await RegisterAsync("user@test.com");
        await ForgotAsync("user@test.com");
        await ForgotAsync("nobody@test.com");

        var known = await ForgotAsync("user@test.com");
        var unknown = await ForgotAsync("nobody@test.com");

        Assert.Equal(HttpStatusCode.TooManyRequests, known.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, unknown.StatusCode);
        Assert.NotNull(known.Headers.RetryAfter);
        Assert.NotNull(unknown.Headers.RetryAfter);
    }

    [Fact]
    public async Task Reset_WithTheLink_ChangesThePasswordEndsSessionsAndCannotBeReused()
    {
        var userId = await RegisterAsync("user@test.com");
        var session = await LoginAsync("user@test.com", Password);
        var token = await RequestLinkAsync("user@test.com");

        var reset = await ResetAsync(token, NewPassword);

        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.False(reset.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await TryLoginAsync("user@test.com", Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync("user@test.com", NewPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(Refresh(session.RefreshToken))).StatusCode);
        Assert.Contains(await ListRefreshTokensAsync(userId), t => t.RevokedReason == RevokedReason.PasswordReset);

        var again = await ResetAsync(token, "another-password");
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal(PasswordResetService.InvalidLinkMessage,
            (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Reset_AfterFailedLogins_LetsTheUserSignInAtOnce()
    {
        await RegisterAsync("user@test.com");
        for (var i = 0; i < 5; i++)
        {
            await TryLoginAsync("user@test.com", "wrong-password");
        }

        await ResetAsync(await RequestLinkAsync("user@test.com"), NewPassword);

        Assert.Equal(HttpStatusCode.OK, (await TryLoginAsync("user@test.com", NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Reset_FromAnotherIp_LetsTheUserSignInAtOnceWhereTheyFailed()
    {
        await RegisterAsync("user@test.com");
        await using var host = await factory.WithTrustedProxyAsync();
        var mobile = host.CreateClient();
        mobile.DefaultRequestHeaders.Add(TrustedProxy.RemoteIpHeader, "203.0.113.7");
        var home = host.CreateClient();
        home.DefaultRequestHeaders.Add(TrustedProxy.RemoteIpHeader, "198.51.100.1");
        for (var i = 0; i < 5; i++)
        {
            await mobile.PostAsJsonAsync("/api/auth/login", new LoginRequest { Identifier = "user@test.com", Password = "wrong-password" });
        }

        var token = await RequestLinkAsync("user@test.com");
        Assert.Equal(HttpStatusCode.NoContent, (await home.PostAsJsonAsync("/api/auth/password/reset", new ResetPasswordRequest
        {
            Token = token, Password = NewPassword, PasswordConfirmation = NewPassword
        })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await mobile.PostAsJsonAsync(
            "/api/auth/login", new LoginRequest { Identifier = "user@test.com", Password = NewPassword })).StatusCode);
    }

    [Fact]
    public async Task Reset_ExpiredLink_IsRefused()
    {
        await RegisterAsync("user@test.com");
        var token = await RequestLinkAsync("user@test.com");
        await ExpireResetTokensAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(token, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Reset_AfterTheEmailChanged_IsRefused()
    {
        var userId = await RegisterAsync("user@test.com");
        var token = await RequestLinkAsync("user@test.com");
        await ChangeEmailAsync(userId, "someone-else@test.com");

        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(token, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Reset_LinkMailedBeforeAPasswordChange_IsRefused()
    {
        await RegisterAsync("user@test.com");
        var token = await RequestLinkAsync("user@test.com");
        var session = await LoginAsync("user@test.com", Password);
        Assert.Equal(HttpStatusCode.NoContent,
            (await _client.SendAsync(ChangePassword(session.AccessToken, Password, NewPassword))).StatusCode);

        var reset = await ResetAsync(token, "another-password1");
        Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
        Assert.Equal(PasswordResetService.InvalidLinkMessage,
            (await reset.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Identifier = "user@test.com", Password = NewPassword })).StatusCode);
    }

    [Fact]
    public async Task Reset_MadeUpToken_IsRefusedWithTheSameMessage()
    {
        var response = await ResetAsync(VerificationTokens.Generate().Token, NewPassword);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(PasswordResetService.InvalidLinkMessage,
            (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
    }

    private sealed record Session(string AccessToken, string RefreshToken);

    private async Task<Guid> RegisterAsync(string email)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = email, Password = Password, PasswordConfirmation = Password, FullName = "Test User"
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!.Id;
    }

    private Task<HttpResponseMessage> TryLoginAsync(string identifier, string password) =>
        _client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Identifier = identifier, Password = password });

    private async Task<Session> LoginAsync(string identifier, string password)
    {
        var response = await TryLoginAsync(identifier, password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return new Session(Cookie(response, "accessToken"), Cookie(response, "refreshToken"));
    }

    private static string Cookie(HttpResponseMessage response, string name) =>
        response.Headers.GetValues("Set-Cookie")
            .Single(h => h.StartsWith($"{name}=", StringComparison.Ordinal))
            .Split(';')[0][$"{name}=".Length..];

    private static HttpRequestMessage Me(string accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private static HttpRequestMessage Refresh(string refreshToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh-token");
        request.Headers.Add("Cookie", $"refreshToken={refreshToken}");
        return request;
    }

    private static HttpRequestMessage ChangePassword(string accessToken, string currentPassword, string newPassword)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/auth/me/password")
        {
            Content = JsonContent.Create(new ChangePasswordRequest
            {
                CurrentPassword = currentPassword, NewPassword = newPassword, NewPasswordConfirmation = newPassword
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private async Task<List<RefreshToken>> ListRefreshTokensAsync(Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().RefreshTokens
            .AsNoTracking().Where(t => t.UserId == userId).ToListAsync();
    }

    private Task<HttpResponseMessage> ForgotAsync(string email) =>
        _client.PostAsJsonAsync("/api/auth/password/forgot", new ForgotPasswordRequest { Email = email });

    private Task<HttpResponseMessage> ResetAsync(string token, string password) =>
        _client.PostAsJsonAsync("/api/auth/password/reset", new ResetPasswordRequest
        {
            Token = token, Password = password, PasswordConfirmation = password
        });

    private async Task<string> RequestLinkAsync(string email)
    {
        Assert.Equal(HttpStatusCode.NoContent, (await ForgotAsync(email)).StatusCode);
        await factory.RunBackgroundJobsAsync();
        return TokenIn(factory.Email.Sent.Last().HtmlBody);
    }

    private static string TokenIn(string body) => ResetTokenPattern().Match(body) is { Success: true } match
        ? match.Groups[1].Value
        : throw new InvalidOperationException("The mail holds no reset link");

    [GeneratedRegex(@"reset-password\?token=([A-Za-z0-9_-]{43})")]
    private static partial Regex ResetTokenPattern();

    private async Task<List<MessageDelivery>> ListDeliveriesAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().MessageDeliveries.AsNoTracking().ToListAsync();
    }

    private async Task ExpireResetTokensAsync()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var token in await context.PasswordResetTokens.ToListAsync())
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

    private async Task DeactivateAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await context.Users.SingleAsync(u => u.Email == email);
        user.SetActive(false, DateTimeOffset.UtcNow);
        await context.SaveChangesAsync();
    }
}
