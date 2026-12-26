using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Repositories;

public interface INotificationRepository
{
    Task AddAsync(Notification notification, CancellationToken cancellationToken = default);

    Task<Notification?> GetInAppForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);

    Task MarkAllReadAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken = default);
}
