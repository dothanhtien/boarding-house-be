using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BoardingHouse.IntegrationTests.Middleware;

public class RateLimitingIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string FirstIp = "203.0.113.5";
    private const string SecondIp = "203.0.113.6";
    private const string AllowedOrigin = "https://allowed.example.com";

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Auth_OverTheLimit_Returns429ProblemWithRetryAfterAndCorsHeaders()
    {
        await using var host = await WithLimitAsync("AuthRequestsPerIp", 2);
        using var client = ClientFrom(host, FirstIp);
        client.DefaultRequestHeaders.Add("Origin", AllowedOrigin);
        await LoginAsync(client);
        await LoginAsync(client);

        var response = await LoginAsync(client);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        // One of the two requests an hour comes back after half an hour
        Assert.Equal(TimeSpan.FromMinutes(30), response.Headers.RetryAfter?.Delta);
        Assert.Equal(AllowedOrigin, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("rate_limited", problem.GetProperty("errorCode").GetString());
        Assert.Equal(1800, problem.GetProperty("retryAfterSeconds").GetInt32());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("correlationId").GetString()));
    }

    [Fact]
    public async Task Auth_CountsEachForwardedAddressApart()
    {
        await using var host = await WithLimitAsync("AuthRequestsPerIp", 1);
        using var first = ClientFrom(host, FirstIp);
        using var second = ClientFrom(host, SecondIp);
        await LoginAsync(first);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(first)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(second)).StatusCode);
    }

    [Theory]
    [InlineData("register")]
    [InlineData("login")]
    [InlineData("verify-email")]
    [InlineData("verify-email/resend")]
    [InlineData("password/forgot")]
    [InlineData("password/reset")]
    public async Task Auth_EveryAnonymousForm_IsLimited(string path)
    {
        await using var host = await WithLimitAsync("AuthRequestsPerIp", 1);
        using var client = ClientFrom(host, FirstIp);

        var allowed = await client.PostAsJsonAsync($"/api/auth/{path}", new { });
        var refused = await client.PostAsJsonAsync($"/api/auth/{path}", new { });

        Assert.Equal(HttpStatusCode.BadRequest, allowed.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
    }

    [Fact]
    public async Task Refresh_DoesNotUseTheAuthLimit()
    {
        await using var host = await WithLimitAsync("AuthRequestsPerIp", 1);
        using var client = ClientFrom(host, FirstIp);

        for (var i = 0; i < 3; i++)
        {
            var response = await client.PostAsync("/api/auth/refresh-token", null);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task Logout_IsNeverLimited()
    {
        await using var host = await WithLimitAsync("AnonymousRequestsPerIp", 1);
        using var client = ClientFrom(host, FirstIp);
        await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/auth/me")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
    }

    [Fact]
    public async Task SignedInUsers_OnOneAddress_AreCountedApart()
    {
        await using var host = await WithLimitAsync("RequestsPerUser", 2);
        using var first = await SignedInClientAsync(host, "First User");
        using var second = await SignedInClientAsync(host, "Second User");
        await first.GetAsync("/api/auth/me");
        await first.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await first.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await second.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task OnlinePayment_CheckoutAndReturn_ShareOneLimitPerUser()
    {
        await using var host = await WithLimitAsync("OnlinePaymentRequestsPerUser", 1);
        using var first = await SignedInClientAsync(host, "First Tenant");
        using var second = await SignedInClientAsync(host, "Second Tenant");
        var checkout = $"/api/me/invoices/{Guid.NewGuid()}/online-payments";

        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await first.PostAsJsonAsync(checkout, new { })).StatusCode);
        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            (await first.PostAsJsonAsync("/api/me/payments/vnpay/return", new { })).StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await second.PostAsJsonAsync(checkout, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task HealthAndIpn_AreNeverLimited()
    {
        await using var host = await WithLimitAsync("AnonymousRequestsPerIp", 1);
        using var client = ClientFrom(host, FirstIp);
        await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/api/auth/me")).StatusCode);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/payment-gateways/vnpay/ipn")).StatusCode);
        }
    }

    // A long window, so no request comes back in the middle of a test
    private Task<WebApplicationFactory<Program>> WithLimitAsync(string setting, int limit) =>
        factory.WithTrustedProxyAsync(builder =>
        {
            builder.UseSetting("RateLimiting:Window", "01:00:00");
            builder.UseSetting($"RateLimiting:{setting}", limit.ToString());
        });

    private static HttpClient ClientFrom(WebApplicationFactory<Program> host, string ip)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.ForwardedFor(ip);
        return client;
    }

    private static async Task<HttpClient> SignedInClientAsync(WebApplicationFactory<Program> host, string fullName)
    {
        var client = ClientFrom(host, FirstIp);
        var (_, email) = await client.RegisterAsync(fullName);
        await client.LoginAsync(email);
        return client;
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client) =>
        client.PostAsJsonAsync(
            "/api/auth/login", new LoginRequest { Identifier = "nobody@test.com", Password = "wrong-password" });
}
