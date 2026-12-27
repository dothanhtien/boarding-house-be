using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using BoardingHouse.Api.Realtime;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace BoardingHouse.IntegrationTests.Realtime;

public class NotificationHubIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private Task SignalAsync(Guid userId) =>
        factory.Services.GetRequiredService<IHubContext<NotificationHub, INotificationHubClient>>()
            .Clients.User(userId.ToString()).NotificationsChanged();

    private static string CreateToken(Guid userId, TimeSpan lifetime) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            TestJwtOptions.Issuer,
            TestJwtOptions.Audience,
            [new Claim(JwtRegisteredClaimNames.Sub, userId.ToString())],
            expires: DateTime.UtcNow.Add(lifetime),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestJwtOptions.Secret)), SecurityAlgorithms.HmacSha256)));

    [Fact]
    public async Task Connect_WithoutAToken_IsRefused()
    {
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => TestHubConnection.OpenAsync(factory, null));

        Assert.Contains("401", exception.ToString());
    }

    [Fact]
    public async Task Connect_WithTheCookie_ReceivesOnlyTheSignalsOfThatUser()
    {
        var (_, userId) = await factory.RegisterAndLoginAsync("Tenant");
        var (_, otherUserId) = await factory.RegisterAndLoginAsync("Other tenant");
        await using var tab = await TestHubConnection.OpenAsync(factory, CreateToken(userId, TimeSpan.FromMinutes(5)));

        await SignalAsync(otherUserId);
        Assert.True(await tab.StaysSilentAsync());

        await SignalAsync(userId);
        await tab.WaitForSignalAsync();
    }

    [Fact]
    public async Task Connection_IsClosedWhenTheTokenExpires()
    {
        var (_, userId) = await factory.RegisterAndLoginAsync("Tenant");
        await using var tab = await TestHubConnection.OpenAsync(factory, CreateToken(userId, TimeSpan.FromSeconds(2)));

        await tab.WaitUntilClosedAsync();
    }

    // Over a real socket: TestServer opens WebSockets itself and skips the origin check
    [Theory]
    [InlineData("https://allowed.example.com", HttpStatusCode.SwitchingProtocols)]
    [InlineData("https://evil.example.com", HttpStatusCode.Forbidden)]
    public async Task Connect_IsLimitedToTheFrontendOrigins(string origin, HttpStatusCode expected)
    {
        var (_, userId) = await factory.RegisterAndLoginAsync("Tenant");
        await using var kestrel = await factory.StartOnKestrelAsync();
        using var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.SetRequestHeader("Origin", origin);
        socket.Options.SetRequestHeader("Cookie", $"accessToken={CreateToken(userId, TimeSpan.FromMinutes(5))}");
        var url = new UriBuilder(kestrel.ClientOptions.BaseAddress) { Scheme = "ws", Path = NotificationHub.Path }.Uri;

        try
        {
            await socket.ConnectAsync(url, CancellationToken.None);
        }
        catch (WebSocketException) when (expected != HttpStatusCode.SwitchingProtocols)
        {
        }

        Assert.Equal(expected, socket.HttpStatusCode);
    }
}
