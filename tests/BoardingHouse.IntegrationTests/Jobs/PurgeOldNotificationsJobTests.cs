using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.IntegrationTests.Jobs;

public class PurgeOldNotificationsJobTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    public Task InitializeAsync() => factory.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task RunAsync_DeletesOnlyWhatWasReadOrSentLongAgo()
    {
        var (userId, _) = await factory.RegisterUserAsync("Tenant");
        var oldMail = Email(userId, "Old mail", sentAt: Now.AddDays(-31));

        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.Notifications.AddRange(
                InApp(userId, "Read long ago", readAt: Now.AddDays(-91)),
                InApp(userId, "Read lately", readAt: Now.AddDays(-89)),
                InApp(userId, "Never read", readAt: null),
                oldMail,
                Email(userId, "Recent mail", sentAt: Now.AddDays(-29)),
                Email(userId, "Pending mail", sentAt: null));
            context.MessageDeliveries.Add(MessageDelivery.Sent(
                new MessageEnvelope(
                    MessageChannel.Email, MessageKind.Notification, userId, "tenant@example.com", null, "Old mail", "Body",
                    MessageBodyFormat.Html, NotificationId: oldMail.Id),
                providerMessageId: null, Now.AddDays(-31), Now.AddDays(-31)));
            await context.SaveChangesAsync();
        }

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<PurgeOldNotificationsJob>().RunAsync();
        }

        Assert.Equal(
            ["Never read", "Pending mail", "Read lately", "Recent mail"],
            (await factory.ListNotificationsAsync()).Select(n => n.Title).Order());

        using (var scope = factory.Services.CreateScope())
        {
            var delivery = await scope.ServiceProvider.GetRequiredService<AppDbContext>().MessageDeliveries.SingleAsync();
            Assert.Equal((null, "Body"), (delivery.NotificationId, delivery.Body));
        }
    }

    private static Notification InApp(Guid userId, string title, DateTimeOffset? readAt)
    {
        var notification = Create(userId, NotificationChannel.InApp, title);
        if (readAt is { } at)
        {
            notification.MarkRead(at);
        }

        return notification;
    }

    private static Notification Email(Guid userId, string title, DateTimeOffset? sentAt)
    {
        var notification = Create(userId, NotificationChannel.Email, title);
        if (sentAt is { } at)
        {
            notification.MarkSent(at);
        }

        return notification;
    }

    private static Notification Create(Guid userId, NotificationChannel channel, string title) => Notification.Create(
        userId, channel, new NotificationMessage(NotificationAudience.Tenant, title), organizationId: null, Now.AddDays(-100));
}
