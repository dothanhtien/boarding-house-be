using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using BoardingHouse.Api.Extensions;
using BoardingHouse.Api.Realtime;
using BoardingHouse.Application.DTOs.Notifications;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using WebSocketOptions = Microsoft.AspNetCore.Builder.WebSocketOptions;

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

    private static async Task<int> GetUnreadCountAsync(HttpClient client) =>
        (await TestJson.ReadDataAsync<UnreadNotificationCountResponse>(
            await client.GetAsync("/api/me/notifications/unread-count"))).Count;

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
        await using var kestrel = await factory.StartOnKestrelAsync();

        Assert.Equal(expected, await ConnectFromOriginAsync(kestrel, origin));
    }

    [Fact]
    public async Task Connect_WithNoConfiguredOrigin_IsRefusedFromAnyOrigin()
    {
        await using var kestrel = await factory.StartOnKestrelAsync(builder => builder.ConfigureTestServices(services =>
        {
            // A later configuration source cannot empty a list, so the registration runs again without one
            services.RemoveAll<IConfigureOptions<WebSocketOptions>>();
            services.AddRealtime(new ConfigurationBuilder().Build());
        }));

        Assert.Equal(HttpStatusCode.Forbidden, await ConnectFromOriginAsync(kestrel, "https://allowed.example.com"));
    }

    private async Task<HttpStatusCode> ConnectFromOriginAsync(WebApplicationFactory<Program> kestrel, string origin)
    {
        var (_, userId) = await factory.RegisterAndLoginAsync("Tenant");
        using var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.SetRequestHeader("Origin", origin);
        socket.Options.SetRequestHeader("Cookie", $"accessToken={CreateToken(userId, TimeSpan.FromMinutes(5))}");
        var url = new UriBuilder(kestrel.ClientOptions.BaseAddress) { Scheme = "ws", Path = NotificationHub.Path }.Uri;

        try
        {
            await socket.ConnectAsync(url, CancellationToken.None);
        }
        catch (WebSocketException) when (socket.HttpStatusCode != 0)
        {
        }

        return socket.HttpStatusCode;
    }

    [Fact]
    public async Task Publish_SignalsEveryTabOfTheUserOnceTheNotificationIsReadable()
    {
        var (client, userId) = await factory.RegisterAndLoginAsync("Tenant");
        var token = CreateToken(userId, TimeSpan.FromMinutes(5));
        await using var tab = await TestHubConnection.OpenAsync(factory, token);
        await using var otherTab = await TestHubConnection.OpenAsync(factory, token);

        await factory.PublishAsync(userId);

        await tab.WaitForSignalAsync();
        await otherTab.WaitForSignalAsync();
        Assert.Equal(1, await GetUnreadCountAsync(client));
    }

    [Fact]
    public async Task Publish_RolledBack_SendsNoSignal()
    {
        var (_, userId) = await factory.RegisterAndLoginAsync("Tenant");
        await using var tab = await TestHubConnection.OpenAsync(factory, CreateToken(userId, TimeSpan.FromMinutes(5)));

        using var scope = factory.Services.CreateScope();
        var publisher = scope.ServiceProvider.GetRequiredService<INotificationPublisher>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await publisher.PublishAsync(
                [userId],
                new NotificationMessage(NotificationAudience.Tenant, "Title", null, null, null),
                [NotificationChannel.InApp],
                organizationId: null,
                ct);
            await unitOfWork.SaveChangesAsync(ct);
            throw new InvalidOperationException("boom");
        }));

        Assert.True(await tab.StaysSilentAsync());
    }

    [Fact]
    public async Task MarkRead_SignalsTheOtherTabs()
    {
        var (client, userId) = await factory.RegisterAndLoginAsync("Tenant");
        await factory.PublishAsync(userId, "First");
        await factory.PublishAsync(userId, "Second");
        var id = (await factory.ListNotificationsAsync())[0].Id;
        await using var tab = await TestHubConnection.OpenAsync(factory, CreateToken(userId, TimeSpan.FromMinutes(5)));

        (await client.PostAsync($"/api/me/notifications/{id}/read", null)).EnsureSuccessStatusCode();
        await tab.WaitForSignalAsync();
        Assert.Equal(1, await GetUnreadCountAsync(client));

        (await client.PostAsync("/api/me/notifications/read-all", null)).EnsureSuccessStatusCode();
        await tab.WaitForSignalAsync();
        Assert.Equal(0, await GetUnreadCountAsync(client));
    }
}
