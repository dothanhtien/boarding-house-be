using System.Net;
using System.Net.Http.Json;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BoardingHouse.IntegrationTests.Middleware;

public class ForwardedHeadersIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string ClientIp = "203.0.113.7";
    private const string Email = "user@test.com";
    private const string Password = "password123";

    private WebApplicationFactory<Program> _proxied = null!;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();
        _proxied = await factory.WithTrustedProxyAsync();
    }

    public async Task DisposeAsync() => await _proxied.DisposeAsync();

    [Fact]
    public async Task Login_FromTrustedProxy_StoresForwardedClientIp()
    {
        var storedIp = await LoginAndGetStoredIpAsync(forwardedFor: ClientIp, remoteIp: TrustedProxy.Ip);

        Assert.Equal(ClientIp, storedIp);
    }

    [Fact]
    public async Task Login_FromUntrustedAddress_IgnoresForwardedFor()
    {
        var storedIp = await LoginAndGetStoredIpAsync(forwardedFor: ClientIp, remoteIp: "198.51.100.1");

        Assert.Equal("198.51.100.1", storedIp);
    }

    [Fact]
    public async Task Login_WithClientSuppliedForwardedFor_UsesAddressAddedByProxy()
    {
        var storedIp = await LoginAndGetStoredIpAsync(forwardedFor: $"1.2.3.4, {ClientIp}", remoteIp: TrustedProxy.Ip);

        Assert.Equal(ClientIp, storedIp);
    }

    private async Task<string?> LoginAndGetStoredIpAsync(string forwardedFor, string remoteIp)
    {
        using var client = _proxied.CreateClient();
        var register = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = Email,
            FullName = "Test User",
            Password = Password,
            PasswordConfirmation = Password
        });
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);

        using var login = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest { Identifier = Email, Password = Password })
        };
        login.Headers.ForwardedFor(forwardedFor, remoteIp);

        var response = await client.SendAsync(login);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = _proxied.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.RefreshTokens.Select(t => t.IpAddress).SingleAsync();
    }
}
