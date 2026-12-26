using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Services.Notifications;

// Only stages the rows: the caller commits them with its own change
public interface INotificationPublisher
{
    // Silently skips inactive users and channels that cannot reach the user
    Task PublishAsync(
        IReadOnlyCollection<Guid> userIds,
        NotificationMessage message,
        IReadOnlyCollection<NotificationChannel> channels,
        Guid? organizationId,
        CancellationToken cancellationToken = default);
}
