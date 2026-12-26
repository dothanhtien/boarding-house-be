using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Repositories;

public class NotificationRepository(AppDbContext context) : INotificationRepository
{
    public async Task AddAsync(Notification notification, CancellationToken cancellationToken = default) =>
        await context.Notifications.AddAsync(notification, cancellationToken);

    public Task<Notification?> GetInAppForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
        context.Notifications
            .FromSql($"SELECT * FROM notifications WHERE id = {id} AND user_id = {userId} AND channel = 'IN_APP' FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    // Bypasses Notification.MarkRead on purpose: a user may have thousands of unread rows
    public Task MarkAllReadAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        context.Notifications
            .Where(n => n.UserId == userId && n.Channel == NotificationChannel.InApp && !n.IsRead)
            .ExecuteUpdateAsync(
                s => s.SetProperty(n => n.IsRead, true).SetProperty(n => n.ReadAt, now), cancellationToken);
}
