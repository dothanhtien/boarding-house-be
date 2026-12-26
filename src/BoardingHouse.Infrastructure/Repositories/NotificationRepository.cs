using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Repositories;

public class NotificationRepository(AppDbContext context) : INotificationRepository
{
    public Task<Notification?> GetInAppForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
        context.Notifications
            .FromSql($"SELECT * FROM notifications WHERE id = {id} AND user_id = {userId} AND channel = 'IN_APP' FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);
}
