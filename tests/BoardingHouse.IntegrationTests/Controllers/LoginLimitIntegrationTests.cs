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

    [Fact]
    public async Task Login_FailuresFromOneIp_DoNotLockTheOwnerOnAnotherIp()
    {
        await RegisterAsync("user@test.com", "0900000001");
        await using var host = await factory.WithTrustedProxyAsync();
        var attacker = host.CreateClient();
        attacker.DefaultRequestHeaders.Add(TrustedProxy.RemoteIpHeader, "203.0.113.7");
        var owner = host.CreateClient();
        owner.DefaultRequestHeaders.Add(TrustedProxy.RemoteIpHeader, "198.51.100.1");

        for (var i = 0; i < 5; i++)
        {
            await LoginAsync(attacker, "user@test.com", "wrong-password");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(attacker, "user@test.com", Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(owner, "user@test.com", Password)).StatusCode);
    }

    [Fact]
    public async Task Login_ParallelGuesses_CheckNoMoreThanTheLimit()
    {
        await RegisterAsync("user@test.com", "0900000001");

        var responses = await Task.WhenAll(Enumerable.Range(0, 15)
            .Select(_ => LoginAsync(factory.CreateClient(), "user@test.com", "wrong-password")));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));
        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task Login_FailuresSpreadOverManyIps_StopAtTheLimitOfTheIdentifier()
    {
        await using var host = await factory.WithTrustedProxyAsync();
        HttpClient From(int i)
        {
            var client = host.CreateClient();
            client.DefaultRequestHeaders.Add(TrustedProxy.RemoteIpHeader, $"203.0.113.{i}");
            return client;
        }

        for (var i = 1; i <= 50; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(From(i), "nobody@test.com", "wrong-password")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(From(51), "nobody@test.com", Password)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(From(51), "other@test.com", Password)).StatusCode);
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
