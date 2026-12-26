using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BoardingHouse.IntegrationTests.Fixtures;

internal static class TestNotifications
{
    public static async Task PublishAsync(
        this WebApplicationFactory<Program> factory,
        Guid userId,
        string title = "Title",
        Guid? organizationId = null,
        params NotificationChannel[] channels)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<INotificationPublisher>().PublishAsync(
            [userId],
            new NotificationMessage(
                NotificationAudience.Tenant, title, "Content", NotificationEntityTypes.Invoice, Guid.NewGuid()),
            channels is [] ? [NotificationChannel.InApp] : channels,
            organizationId);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync();
    }

    public static async Task<List<Notification>> ListNotificationsAsync(this WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Notifications
            .AsNoTracking()
            .OrderBy(n => n.CreatedAt)
            .ThenBy(n => n.Channel)
            .ToListAsync();
    }
}
