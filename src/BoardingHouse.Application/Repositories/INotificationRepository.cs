using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Repositories;

public interface INotificationRepository
{
    Task AddAsync(Notification notification, CancellationToken cancellationToken = default);

    Task<Notification?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Notification?> GetInAppForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);

    Task MarkAllReadAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken = default);

    Task<Notification?> GetNextDueForUpdateAsync(
        NotificationChannel channel, DateTimeOffset now, CancellationToken cancellationToken = default);

    Task PostponeDueAsync(
        NotificationChannel channel, DateTimeOffset now, DateTimeOffset until, CancellationToken cancellationToken = default);

    Task<int> DeleteReadBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default);

    Task<int> DeleteSentBeforeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken = default);
}
