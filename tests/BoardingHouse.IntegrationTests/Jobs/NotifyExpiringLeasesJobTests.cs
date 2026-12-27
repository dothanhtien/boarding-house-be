using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Jobs;

public class NotifyExpiringLeasesJobTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly HttpClient _client = factory.CreateClient();
    private Guid _adminId;
    private Guid _organizationId;
    private Guid _roomId;
    private Guid _tenantId;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();
        await factory.LoginAsPlatformAdminAsync(_client);
        _adminId = (await factory.RegisterUserAsync("Owner")).UserId;
        _organizationId = await _client.CreateOrganizationAsync("Lease Org", _adminId);
        _roomId = await _client.CreateRoomAsync(await _client.CreatePropertyAsync(_organizationId, "Lease Property"), "101");
        _tenantId = (await factory.RegisterUserAsync("Tenant")).UserId;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<Guid> CreateLeaseAsync(DateOnly startDate, DateOnly? endDate, Guid? previousLeaseId = null)
    {
        var response = await _client.PostAsJsonAsync("/api/leases", new CreateLeaseRequest
        {
            RoomId = _roomId,
            PreviousLeaseId = previousLeaseId,
            StartDate = startDate,
            EndDate = endDate,
            MonthlyRent = 3_000_000,
            DepositAmount = 0,
            Tenants = [new CreateLeaseTenantRequest { UserId = _tenantId, IsRepresentative = true }]
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadDataAsync<LeaseResponse>(response)).Id;
    }

    private async Task<Guid> CreateActiveLeaseAsync(DateOnly endDate)
    {
        var id = await CreateLeaseAsync(Today.AddMonths(-2), endDate);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsync($"/api/leases/{id}/activate", null)).StatusCode);
        return id;
    }

    private async Task SetUsersActiveAsync(bool isActive)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users
            .Where(u => u.Id == _adminId || u.Id == _tenantId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, isActive));
    }

    private async Task RunJobAsync(DateOnly today)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotifyExpiringLeasesJob>().RunAsync(today);
    }

    [Fact]
    public async Task Run_TellsTheAdminAndTheRepresentative_OncePerMilestone()
    {
        var endDate = Today.AddDays(40);
        var leaseId = await CreateActiveLeaseAsync(endDate);

        await RunJobAsync(endDate.AddDays(-31));
        Assert.Empty(await factory.ListNotificationsAsync());

        await RunJobAsync(endDate.AddDays(-30));
        await RunJobAsync(endDate.AddDays(-29));

        var notifications = await factory.ListNotificationsAsync();
        Assert.Equal(4, notifications.Count);
        Assert.All(notifications, n => Assert.Equal((Guid?)leaseId, n.EntityId));
        Assert.Equal(
            new[] { (_adminId, NotificationAudience.Manage), (_tenantId, NotificationAudience.Tenant) }.Order(),
            notifications.Where(n => n.Channel == NotificationChannel.InApp).Select(n => (n.UserId, n.Audience)).Order());

        await RunJobAsync(endDate.AddDays(-7));
        await RunJobAsync(endDate);
        Assert.Equal(8, (await factory.ListNotificationsAsync()).Count);
    }

    [Fact]
    public async Task Run_InParallel_NotifiesOnce()
    {
        var endDate = Today.AddDays(20);
        await CreateActiveLeaseAsync(endDate);

        await Task.WhenAll(RunJobAsync(Today), RunJobAsync(Today), RunJobAsync(Today));

        Assert.Equal(4, (await factory.ListNotificationsAsync()).Count);
    }

    [Fact]
    public async Task Run_EndDateMoved_NotifiesAgain()
    {
        var leaseId = await CreateActiveLeaseAsync(Today.AddDays(20));
        await RunJobAsync(Today);

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Leases
                .Where(l => l.Id == leaseId)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.EndDate, Today.AddDays(25)));
        }

        await RunJobAsync(Today);

        Assert.Equal(8, (await factory.ListNotificationsAsync()).Count);
    }

    [Fact]
    public async Task Run_NobodyToTell_TriesAgainLater()
    {
        await CreateActiveLeaseAsync(Today.AddDays(20));
        await SetUsersActiveAsync(false);
        await RunJobAsync(Today);

        await SetUsersActiveAsync(true);
        await RunJobAsync(Today);

        Assert.Equal(4, (await factory.ListNotificationsAsync()).Count);
    }

    [Fact]
    public async Task Run_RenewedLease_NotifiesNobody()
    {
        var endDate = Today.AddDays(20);
        var leaseId = await CreateActiveLeaseAsync(endDate);
        await CreateLeaseAsync(endDate.AddDays(1), endDate: null, previousLeaseId: leaseId);

        await RunJobAsync(Today);

        Assert.Empty(await factory.ListNotificationsAsync());
    }
}
