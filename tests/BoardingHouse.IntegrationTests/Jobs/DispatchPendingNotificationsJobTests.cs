using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Jobs;

public class DispatchPendingNotificationsJobTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Publish_RolledBack_LeavesNoRow()
    {
        var (userId, _) = await factory.RegisterUserAsync("Tenant");

        using (var scope = factory.Services.CreateScope())
        {
            var publisher = scope.ServiceProvider.GetRequiredService<INotificationPublisher>();
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
                {
                    await publisher.PublishAsync(
                        [userId], new NotificationMessage(NotificationAudience.Tenant, "Title"), [NotificationChannel.InApp], null, ct);
                    await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(ct);
                    throw new InvalidOperationException("The business change failed");
                }));
        }

        Assert.Empty(await factory.ListNotificationsAsync());
    }

    [Fact]
    public async Task RunAsync_SendsTheEmailAndLogsItAgainstTheNotification()
    {
        var (userId, email) = await factory.RegisterUserAsync("Tenant");
        await factory.PublishAsync(userId, channels: [NotificationChannel.InApp, NotificationChannel.Email]);

        await RunJobAsync();
        await RunJobAsync();

        var mail = Assert.Single(factory.Email.Sent);
        Assert.Equal((email, "Title"), (mail.To, mail.Subject));

        var notification = await SingleEmailAsync();
        Assert.Equal(
            (NotificationDeliveryStatus.Delivered, 1, (DateTimeOffset?)null),
            (notification.DeliveryStatus, notification.AttemptCount, notification.NextAttemptAt));
        Assert.NotNull(notification.SentAt);

        var delivery = await SingleDeliveryAsync();
        Assert.Equal(
            (MessageKind.Notification, (Guid?)notification.Id, (Guid?)userId),
            (delivery.Kind, delivery.NotificationId, delivery.UserId));
    }

    [Fact]
    public async Task RunAsync_ProviderKeepsFailing_GivesUpAfterFiveAttempts()
    {
        await PublishEmailAsync();
        factory.Email.FailWith = new InvalidOperationException("Connection refused");

        for (var attempt = 1; attempt <= Notification.MaxAttempts; attempt++)
        {
            await RunJobAsync();
            Assert.Equal(attempt, (await SingleEmailAsync()).AttemptCount);
            await RunJobAsync();
            Assert.Equal(attempt, (await SingleEmailAsync()).AttemptCount);
            await MakeDueAsync();
        }

        var notification = await SingleEmailAsync();
        Assert.Equal(
            (NotificationDeliveryStatus.Failed, "Connection refused"), (notification.DeliveryStatus, notification.LastError));
    }

    [Theory]
    [InlineData(24 * 60)]
    [InlineData(15)]
    public async Task RunAsync_ProviderUnavailable_PostponesEveryDueEmailWithoutCountingTheAttempt(int minutes)
    {
        var retryAfter = TimeSpan.FromMinutes(minutes);
        await PublishEmailAsync();
        await PublishEmailAsync();
        factory.Email.FailWith = new EmailProviderUnavailableException("Try again later", retryAfter, new IOException());

        await RunJobAsync();

        var notifications = await factory.ListNotificationsAsync();
        Assert.All(notifications, n =>
        {
            Assert.Equal((NotificationDeliveryStatus.Pending, 0), (n.DeliveryStatus, n.AttemptCount));
            Assert.InRange(n.NextAttemptAt!.Value - DateTimeOffset.UtcNow, retryAfter - TimeSpan.FromMinutes(1), retryAfter);
        });
        Assert.Single(notifications, n => n.LastError == "Try again later");
        await SingleDeliveryAsync();
    }

    [Fact]
    public async Task RunAsync_ResultNeverRecorded_GivesUpOnceTheAttemptsAreUsed()
    {
        await PublishEmailAsync();
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Notifications
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.AttemptCount, Notification.MaxAttempts));
        }

        await RunJobAsync();

        Assert.Empty(factory.Email.Sent);
        var notification = await SingleEmailAsync();
        Assert.Equal(
            (NotificationDeliveryStatus.Failed, DispatchPendingNotificationsJob.NoAttemptLeftError),
            (notification.DeliveryStatus, notification.LastError));
    }

    [Fact]
    public async Task RunAsync_OutOfTime_LeavesTheRestToTheNextRun()
    {
        await PublishEmailAsync();
        await PublishEmailAsync();

        using (var scope = factory.Services.CreateScope())
        {
            var job = scope.ServiceProvider.GetRequiredService<DispatchPendingNotificationsJob>();
            job.MaxDuration = TimeSpan.Zero;
            await job.RunAsync();
        }

        Assert.Single(factory.Email.Sent);
        await RunJobAsync();
        Assert.Equal(2, factory.Email.Sent.Count);
    }

    [Fact]
    public async Task RunAsync_ParallelRuns_SendEachEmailOnce()
    {
        for (var i = 0; i < 10; i++)
        {
            await PublishEmailAsync();
        }

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => RunJobAsync()));

        Assert.Equal(10, factory.Email.Sent.Count);
        Assert.Equal(10, factory.Email.Sent.Select(m => m.To).Distinct().Count());
        Assert.All(await factory.ListNotificationsAsync(), n => Assert.Equal(NotificationDeliveryStatus.Delivered, n.DeliveryStatus));
    }

    [Fact]
    public async Task RunAsync_ClaimedByAProcessThatDied_IsSentOnceTheClaimExpires()
    {
        await PublishEmailAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await context.Notifications.SingleAsync()).Claim(DateTimeOffset.UtcNow);
            await context.SaveChangesAsync();
        }

        await RunJobAsync();
        Assert.Empty(factory.Email.Sent);

        await MakeDueAsync();
        await RunJobAsync();
        Assert.Single(factory.Email.Sent);
    }

    [Fact]
    public async Task RunAsync_ClaimTakenOverDuringTheSend_IgnoresTheLateFailure()
    {
        await PublishEmailAsync();
        factory.Email.DuringSend = TakeOverLastAttemptAsync;
        factory.Email.FailWith = new InvalidOperationException("Connection reset");

        await RunJobAsync();

        var notification = await SingleEmailAsync();
        Assert.Equal(
            (NotificationDeliveryStatus.Pending, Notification.MaxAttempts, (string?)null),
            (notification.DeliveryStatus, notification.AttemptCount, notification.LastError));
    }

    [Fact]
    public async Task RunAsync_ClaimTakenOverDuringTheSend_StillRecordsThatTheMailLeft()
    {
        await PublishEmailAsync();
        factory.Email.DuringSend = TakeOverLastAttemptAsync;

        await RunJobAsync();

        Assert.Equal(NotificationDeliveryStatus.Delivered, (await SingleEmailAsync()).DeliveryStatus);
    }

    [Fact]
    public async Task RunAsync_SentButNeverSettled_IsDeliveredWithoutSendingAgain()
    {
        await PublishEmailAsync();
        await RunJobAsync();
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Notifications.ExecuteUpdateAsync(s => s
                .SetProperty(n => n.DeliveryStatus, NotificationDeliveryStatus.Pending)
                .SetProperty(n => n.SentAt, (DateTimeOffset?)null)
                .SetProperty(n => n.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        }

        await RunJobAsync();

        Assert.Single(factory.Email.Sent);
        var notification = await SingleEmailAsync();
        Assert.Equal(NotificationDeliveryStatus.Delivered, notification.DeliveryStatus);
        Assert.Equal((await SingleDeliveryAsync()).AttemptedAt, notification.SentAt);
    }

    [Fact]
    public async Task RunAsync_UserDeactivatedSincePublishing_GivesUpWithoutSending()
    {
        var userId = await PublishEmailAsync();
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users
                .Where(u => u.Id == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false));
        }

        await RunJobAsync();

        Assert.Empty(factory.Email.Sent);
        var notification = await SingleEmailAsync();
        Assert.Equal(
            (NotificationDeliveryStatus.Failed, DispatchPendingNotificationsJob.UnreachableError),
            (notification.DeliveryStatus, notification.LastError));
    }

    [Fact]
    public async Task RunAsync_EmailDisabled_KeepsTheRowUntilItIsTurnedOn()
    {
        await PublishEmailAsync();
        await using var disabled = await factory.WithWebHostBuilderAsync(b => b.UseSetting("Email:Mode", "Disabled"));

        await RunJobAsync(disabled);
        var waiting = await SingleEmailAsync();
        Assert.Equal((NotificationDeliveryStatus.Pending, 0), (waiting.DeliveryStatus, waiting.AttemptCount));

        await RunJobAsync();
        Assert.Single(factory.Email.Sent);
    }

    [Fact]
    public async Task RunAsync_DryRun_MarksTheRowDeliveredWithoutSending()
    {
        await PublishEmailAsync();
        await using var dryRun = await factory.WithWebHostBuilderAsync(b => b.UseSetting("Email:Mode", "DryRun"));

        await RunJobAsync(dryRun);

        Assert.Empty(factory.Email.Sent);
        Assert.Equal(NotificationDeliveryStatus.Delivered, (await SingleEmailAsync()).DeliveryStatus);
        Assert.Equal(MessageDeliveryStatus.Simulated, (await SingleDeliveryAsync()).Status);
    }

    private async Task<Guid> PublishEmailAsync()
    {
        var (userId, _) = await factory.RegisterUserAsync("Tenant");
        await factory.PublishAsync(userId, channels: NotificationChannel.Email);
        return userId;
    }

    private async Task RunJobAsync(WebApplicationFactory<Program>? host = null)
    {
        using var scope = (host ?? factory).Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DispatchPendingNotificationsJob>().RunAsync();
    }

    private async Task TakeOverLastAttemptAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Notifications.ExecuteUpdateAsync(s => s
            .SetProperty(n => n.AttemptCount, Notification.MaxAttempts)
            .SetProperty(n => n.NextAttemptAt, DateTimeOffset.UtcNow.AddMinutes(20)));
    }

    private async Task MakeDueAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Notifications
            .Where(n => n.DeliveryStatus == NotificationDeliveryStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
    }

    private async Task<Notification> SingleEmailAsync() =>
        Assert.Single(await factory.ListNotificationsAsync(), n => n.Channel == NotificationChannel.Email);

    private async Task<MessageDelivery> SingleDeliveryAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().MessageDeliveries.AsNoTracking().SingleAsync();
    }
}
