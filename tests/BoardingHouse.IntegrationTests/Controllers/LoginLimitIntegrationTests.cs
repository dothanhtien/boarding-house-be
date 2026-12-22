using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.Services;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Controllers;

public class LoginLimitIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Password = "password123";
    private readonly HttpClient _client = factory.CreateClient();

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Login_FiveFailures_RefusesEvenTheRightPasswordUntilTheWindowEnds()
    {
        await RegisterAsync("user@test.com", "0900000001");
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(_client, "user@test.com", "wrong-password")).StatusCode);
        }

        var response = await LoginAsync(_client, "user@test.com", Password);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.FromMinutes(14));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(AuthService.TooManyFailedLoginsMessage, problem.GetProperty("title").GetString());
        Assert.Equal("rate_limited", problem.GetProperty("errorCode").GetString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Login_FailuresOnTheEmail_DoNotLockThePhoneOfTheSameUser()
    {
        await RegisterAsync("user@test.com", "0900000001");
        for (var i = 0; i < 5; i++)
        {
            await LoginAsync(_client, "user@test.com", "wrong-password");
        }

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(_client, "0900000001", Password)).StatusCode);
    }

    [Fact]
    public async Task Login_UnknownIdentifier_IsLimitedTheSame()
    {
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(_client, "nobody@test.com", Password)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(_client, "nobody@test.com", Password)).StatusCode);
    }

    [Fact]
    public async Task Login_Success_ClearsTheFailuresOfTheIdentifier()
    {
        await RegisterAsync("user@test.com", "0900000001");
        for (var i = 0; i < 4; i++)
        {
            await LoginAsync(_client, "user@test.com", "wrong-password");
        }

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(_client, "user@test.com", Password)).StatusCode);

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(_client, "user@test.com", "wrong-password")).StatusCode);
        }
    }

    [Fact]
    public async Task Login_TwentyFailuresFromOneIp_RefusesEveryIdentifierFromThatIp()
    {
        await using var host = await factory.WithTrustedProxyAsync();
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TrustedProxy.RemoteIpHeader, "203.0.113.7");

        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await LoginAsync(client, $"nobody{i % 5}@test.com", "wrong-password")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(client, "nobody9@test.com", Password)).StatusCode);

        var otherIp = host.CreateClient();
        otherIp.DefaultRequestHeaders.Add(TrustedProxy.RemoteIpHeader, "198.51.100.1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(otherIp, "nobody9@test.com", Password)).StatusCode);
    }

    private async Task RegisterAsync(string email, string phone)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = email,
            Phone = phone,
            Password = Password,
            PasswordConfirmation = Password,
            FullName = "Test User"
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string identifier, string password) =>
        client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Identifier = identifier, Password = password });
}
