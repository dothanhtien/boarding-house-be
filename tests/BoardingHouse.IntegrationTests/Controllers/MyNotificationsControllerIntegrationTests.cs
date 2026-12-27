using System.Net;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Notifications;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.IntegrationTests.Fixtures;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers;

public class MyNotificationsControllerIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private const string Url = "/api/me/notifications";

    private HttpClient _client = null!;
    private Guid _userId;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();
        (_client, _userId) = await factory.RegisterAndLoginAsync("Tenant");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<PagedResult<NotificationResponse>> GetPageAsync(string query = "")
    {
        var response = await _client.GetAsync($"{Url}{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<PagedResult<NotificationResponse>>(response);
    }

    private async Task<int> GetUnreadCountAsync()
    {
        var response = await _client.GetAsync($"{Url}/unread-count");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadDataAsync<UnreadNotificationCountResponse>(response)).Count;
    }

    [Fact]
    public async Task GetAll_Anonymous_Returns401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Url)).StatusCode);

    [Fact]
    public async Task GetAll_ReturnsOwnInAppNotificationsNewestFirst()
    {
        var (otherUserId, _) = await factory.RegisterUserAsync("Other tenant");
        await factory.PublishAsync(_userId, "First", channels: [NotificationChannel.InApp, NotificationChannel.Email]);
        await factory.PublishAsync(_userId, "Second");
        await factory.PublishAsync(otherUserId, "Not mine");

        var page = await GetPageAsync();

        Assert.Equal(["Second", "First"], page.Items.Select(n => n.Title));
        var first = page.Items[1];
        Assert.Equal(
            (NotificationAudience.Tenant, "Content", NotificationEntityTypes.Invoice, false, null),
            (first.Audience, first.Content, first.EntityType, first.IsRead, first.ReadAt));
        Assert.NotNull(first.EntityId);

        var second = await GetPageAsync("?page=2&pageSize=1");
        Assert.Equal((2, "First"), (second.TotalItems, Assert.Single(second.Items).Title));
    }

    [Fact]
    public async Task GetAll_OrganizationHeader_IsIgnored()
    {
        var (_, organizationA) = await factory.CreateOtherOrganizationMemberClientAsync();
        var (_, organizationB) = await factory.CreateOtherOrganizationMemberClientAsync();
        await factory.PublishAsync(_userId, "From A", organizationA);
        await factory.PublishAsync(_userId, "From B", organizationB);
        _client.DefaultRequestHeaders.Add("X-Organization-Id", organizationA.ToString());

        var page = await GetPageAsync();

        Assert.Equal([organizationB, organizationA], page.Items.Select(n => n.OrganizationId!.Value));
        Assert.Equal(2, await GetUnreadCountAsync());
    }

    [Fact]
    public async Task GetUnreadCount_CountsOwnInAppNotificationsOnly()
    {
        var (otherUserId, _) = await factory.RegisterUserAsync("Other tenant");
        Assert.Equal(0, await GetUnreadCountAsync());

        await factory.PublishAsync(_userId, channels: [NotificationChannel.InApp, NotificationChannel.Email]);
        await factory.PublishAsync(otherUserId);

        Assert.Equal(1, await GetUnreadCountAsync());
    }

    [Fact]
    public async Task MarkRead_Twice_Returns204AndKeepsTheFirstTime()
    {
        await factory.PublishAsync(_userId, "Read me");
        await factory.PublishAsync(_userId, "Not me");
        var id = (await GetPageAsync()).Items.Single(n => n.Title == "Read me").Id;

        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"{Url}/{id}/read", null)).StatusCode);
        var readAt = (await GetPageAsync()).Items.Single(n => n.Id == id).ReadAt;
        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"{Url}/{id}/read", null)).StatusCode);

        var read = (await GetPageAsync()).Items.Single(n => n.Id == id);
        Assert.True(read.IsRead);
        Assert.NotNull(readAt);
        Assert.Equal(readAt, read.ReadAt);
        Assert.Equal("Not me", Assert.Single((await GetPageAsync("?unreadOnly=true")).Items).Title);
        Assert.Equal(1, await GetUnreadCountAsync());
    }

    [Fact]
    public async Task MarkRead_NotificationOfAnotherUserOrChannel_Returns404()
    {
        var (otherUserId, _) = await factory.RegisterUserAsync("Other tenant");
        await factory.PublishAsync(otherUserId);
        await factory.PublishAsync(_userId, channels: NotificationChannel.Email);

        foreach (var notification in await factory.ListNotificationsAsync())
        {
            var response = await _client.PostAsync($"{Url}/{notification.Id}/read", null);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        Assert.All(await factory.ListNotificationsAsync(), n => Assert.False(n.IsRead));
    }

    [Fact]
    public async Task MarkAllRead_LeavesOtherUsersAndOtherChannelsAlone()
    {
        var (otherUserId, _) = await factory.RegisterUserAsync("Other tenant");
        await factory.PublishAsync(_userId, channels: [NotificationChannel.InApp, NotificationChannel.Email]);
        await factory.PublishAsync(_userId);
        await factory.PublishAsync(otherUserId);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.PostAsync($"{Url}/read-all", null)).StatusCode);

        Assert.Equal(0, await GetUnreadCountAsync());
        var notifications = await factory.ListNotificationsAsync();
        Assert.Equal(2, notifications.Count(n => n.IsRead && n.ReadAt is not null));
        Assert.All(
            notifications.Where(n => n.IsRead),
            n => Assert.Equal((_userId, NotificationChannel.InApp), (n.UserId, n.Channel)));
    }
}
