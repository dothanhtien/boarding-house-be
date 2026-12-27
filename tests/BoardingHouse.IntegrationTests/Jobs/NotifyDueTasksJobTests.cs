using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.DTOs.Tasks;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Jobs;

public class NotifyDueTasksJobTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly HttpClient _client = factory.CreateClient();
    private Guid _actorId;
    private Guid _adminId;
    private Guid _organizationId;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();
        _actorId = await factory.LoginAsPlatformAdminAsync(_client);
        _adminId = (await factory.RegisterUserAsync("Owner")).UserId;
        _organizationId = await _client.CreateOrganizationAsync("Task Org", _adminId);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<Guid> CreateTaskAsync(DateOnly dueDate)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/tasks",
            new CreateTaskRequest { OrganizationId = _organizationId, Title = "Replace the light bulb", DueDate = dueDate },
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadDataAsync<TaskDetailResponse>(response)).Id;
    }

    private async Task SetAssigneeAsync(Guid taskId, Guid assigneeId)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Tasks
            .Where(t => t.Id == taskId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.AssigneeId, assigneeId));
    }

    private async Task UpdateTaskAsync(Guid taskId, UpdateTaskRequest request)
    {
        var response = await _client.PatchAsJsonAsync($"/api/tasks/{taskId}", request, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task SetAdminActiveAsync(bool isActive)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users
            .Where(u => u.Id == _adminId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, isActive));
    }

    private async Task RunJobAsync(DateOnly today)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotifyDueTasksJob>().RunAsync(today);
    }

    [Fact]
    public async Task Run_UnassignedTask_TellsTheAdminOnTheDueDateAndOnceMoreWhenLate()
    {
        var taskId = await CreateTaskAsync(Today);

        await RunJobAsync(Today.AddDays(-1));
        Assert.Empty(await factory.ListNotificationsAsync());

        foreach (var day in new[] { 0, 0, 1, 2 })
        {
            await RunJobAsync(Today.AddDays(day));
        }

        var notifications = await factory.ListNotificationsAsync();
        Assert.Equal(
            ["Task due today: Replace the light bulb", "Overdue task: Replace the light bulb"], notifications.Select(n => n.Title));
        Assert.All(notifications, n => Assert.Equal(
            (_adminId, NotificationChannel.InApp, (Guid?)taskId), (n.UserId, n.Channel, n.EntityId)));
    }

    [Fact]
    public async Task Run_InParallel_NotifiesOnce()
    {
        await CreateTaskAsync(Today);

        await Task.WhenAll(RunJobAsync(Today), RunJobAsync(Today), RunJobAsync(Today));

        Assert.Single(await factory.ListNotificationsAsync());
    }

    [Fact]
    public async Task Run_AssigneeOutsideTheOrganization_TellsTheAdminInstead()
    {
        await SetAssigneeAsync(await CreateTaskAsync(Today), _actorId);

        await RunJobAsync(Today);

        Assert.Equal(_adminId, Assert.Single(await factory.ListNotificationsAsync()).UserId);
    }

    [Fact]
    public async Task Run_AssignedTask_TellsTheAssigneeOnly()
    {
        var staffId = (await factory.RegisterUserAsync("Staff")).UserId;
        await factory.AddOrganizationMemberAsync(_organizationId, staffId, RoleSlugs.OrganizationStaff);
        await SetAssigneeAsync(await CreateTaskAsync(Today), staffId);

        await RunJobAsync(Today);

        Assert.Equal(staffId, Assert.Single(await factory.ListNotificationsAsync()).UserId);
    }

    [Fact]
    public async Task Run_DueDateMoved_NotifiesAgain()
    {
        var taskId = await CreateTaskAsync(Today);
        await RunJobAsync(Today);

        await UpdateTaskAsync(taskId, new UpdateTaskRequest { DueDate = Today.AddDays(5) });
        await RunJobAsync(Today.AddDays(5));

        Assert.Equal(2, (await factory.ListNotificationsAsync()).Count);
    }

    [Fact]
    public async Task Run_SnoozeEndsLongAfterTheDueDate_NotifiesOnceItEnds()
    {
        var taskId = await CreateTaskAsync(Today);
        await UpdateTaskAsync(taskId, new UpdateTaskRequest { SnoozedUntil = Today.AddDays(10) });

        await RunJobAsync(Today.AddDays(9));
        Assert.Empty(await factory.ListNotificationsAsync());

        await RunJobAsync(Today.AddDays(10));
        Assert.StartsWith("Overdue task", Assert.Single(await factory.ListNotificationsAsync()).Title);
    }

    [Fact]
    public async Task Run_NobodyToTell_TriesAgainLater()
    {
        await CreateTaskAsync(Today);
        await SetAdminActiveAsync(false);
        await RunJobAsync(Today);

        await SetAdminActiveAsync(true);
        await RunJobAsync(Today);

        Assert.Equal(_adminId, Assert.Single(await factory.ListNotificationsAsync()).UserId);
    }

    [Fact]
    public async Task Run_SnoozedClosedAndLongOverdueTasks_NotifyNobody()
    {
        await UpdateTaskAsync(await CreateTaskAsync(Today), new UpdateTaskRequest { SnoozedUntil = Today.AddDays(1) });
        var doneId = await CreateTaskAsync(Today);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync($"/api/tasks/{doneId}/complete", null)).StatusCode);
        await CreateTaskAsync(Today.AddDays(-8));

        await RunJobAsync(Today);

        Assert.Empty(await factory.ListNotificationsAsync());
    }
}
