using System.Net;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BoardingHouse.IntegrationTests.Middleware;

public class RateLimitingIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string FirstIp = "203.0.113.5";

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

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

    // A long window, so none of them can end in the middle of a test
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
}
