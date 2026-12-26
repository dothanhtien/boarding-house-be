using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Converters;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Repositories;

public class NotificationRepository(AppDbContext context) : INotificationRepository
{
    public async Task AddAsync(Notification notification, CancellationToken cancellationToken = default) =>
        await context.Notifications.AddAsync(notification, cancellationToken);

    public Task<Notification?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.Notifications
            .FromSql($"SELECT * FROM notifications WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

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

    // Sorted and limited in the SQL: OrderBy().Take(1) in LINQ would lock every due row before picking one
    public async Task<Notification?> GetNextDueForUpdateAsync(
        NotificationChannel channel, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var channelValue = (string)NotificationChannelDbValueConverter.Instance.ConvertToProvider(channel)!;

        return (await context.Notifications
                .FromSql($"""
                    SELECT * FROM notifications
                    WHERE delivery_status = 'PENDING' AND channel = {channelValue} AND next_attempt_at <= {now}
                    ORDER BY next_attempt_at, id
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(cancellationToken))
            .SingleOrDefault();
    }

    public Task PostponeDueAsync(
        NotificationChannel channel, DateTimeOffset now, DateTimeOffset until, CancellationToken cancellationToken = default) =>
        context.Notifications
            .Where(n => n.DeliveryStatus == NotificationDeliveryStatus.Pending && n.Channel == channel && n.NextAttemptAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.NextAttemptAt, until), cancellationToken);

    public Task<int> DeleteReadBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default) =>
        context.Notifications
            .Where(n => n.Channel == NotificationChannel.InApp && n.ReadAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);

    public Task<int> DeleteSentBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default) =>
        context.Notifications
            .Where(n => n.Channel != NotificationChannel.InApp && n.SentAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
}
