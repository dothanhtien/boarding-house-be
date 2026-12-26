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
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var message = new NotificationMessage(
            NotificationAudience.Tenant, title, "Content", NotificationEntityTypes.Invoice, Guid.NewGuid());
        context.Notifications.AddRange((channels is [] ? [NotificationChannel.InApp] : channels)
            .Select(channel => Notification.Create(userId, channel, message, organizationId, DateTimeOffset.UtcNow)));
        await context.SaveChangesAsync();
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
