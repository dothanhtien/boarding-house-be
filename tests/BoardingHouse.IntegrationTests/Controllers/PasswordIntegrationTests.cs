using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Application.Services;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Controllers;

public class PasswordIntegrationTests(PostgresApiFactory factory)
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
        // iat has whole seconds: a token issued in the same second as the change still passes
        await Task.Delay(TimeSpan.FromSeconds(1.1));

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
}
