using System.Net;
using System.Net.Http.Json;
using BoardingHouse.Application.DTOs.Tasks;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.IntegrationTests.Fixtures;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers;

public class TaskNotificationsIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();
    private Guid _actorId;
    private Guid _ownerId;
    private Guid _organizationId;
    private Guid _propertyId;
    private Guid _roomId;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();
        _actorId = await factory.LoginAsPlatformAdminAsync(_client);
        _ownerId = (await factory.RegisterUserAsync("Owner")).UserId;
        _organizationId = await _client.CreateOrganizationAsync("Task Org", _ownerId);
        _propertyId = await _client.CreatePropertyAsync(_organizationId, "Task Property");
        _roomId = await _client.CreateRoomAsync(_propertyId, "101");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<TaskDetailResponse> CreateAsync(Guid? assigneeId)
    {
        var response = await _client.PostAsJsonAsync("/api/tasks", new CreateTaskRequest
        {
            OrganizationId = _organizationId,
            PropertyId = _propertyId,
            RoomId = _roomId,
            Title = "Replace the light bulb",
            AssigneeId = assigneeId
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadDataAsync<TaskDetailResponse>(response);
    }

    private async Task AssignAsync(Guid taskId, Guid? assigneeId)
    {
        var response = await _client.PatchAsJsonAsync(
            $"/api/tasks/{taskId}", new UpdateTaskRequest { AssigneeId = assigneeId }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Create_AssignedToSomebodyElse_NotifiesThemInApp()
    {
        var task = await CreateAsync(_ownerId);

        var notification = Assert.Single(await factory.ListNotificationsAsync());
        Assert.Equal(
            (_ownerId, NotificationChannel.InApp, NotificationAudience.Manage, NotificationEntityTypes.Task, (Guid?)task.Id),
            (notification.UserId, notification.Channel, notification.Audience, notification.EntityType, notification.EntityId));
        Assert.Equal("Task assigned to you: Replace the light bulb", notification.Title);
        Assert.Equal("Room 101 (Task Property)", notification.Content);
    }

    [Fact]
    public async Task Update_NotifiesOnlyWhenSomebodyElseGetsTheTask()
    {
        var task = await CreateAsync(assigneeId: null);
        Assert.Empty(await factory.ListNotificationsAsync());

        await AssignAsync(task.Id, _ownerId);
        await AssignAsync(task.Id, _ownerId);
        Assert.Single(await factory.ListNotificationsAsync());
    }

    [Fact]
    public async Task Create_ForOneself_NotifiesNobody()
    {
        var organizationId = await _client.CreateOrganizationAsync("My Org", _actorId);
        var response = await _client.PostAsJsonAsync("/api/tasks", new CreateTaskRequest
        {
            OrganizationId = organizationId,
            Title = "Call the plumber",
            AssigneeId = _actorId
        }, JsonOptions);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Empty(await factory.ListNotificationsAsync());
    }
}
