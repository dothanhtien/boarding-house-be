using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Services.Notifications;

public sealed class NotificationPublisher(
    INotificationRepository notificationRepository,
    IUserRepository userRepository,
    IEnumerable<INotificationChannelSender> senders,
    INotificationSignal notificationSignal,
    IUnitOfWork unitOfWork) : INotificationPublisher
{
    public async Task PublishAsync(
        IReadOnlyCollection<Guid> userIds,
        NotificationMessage message,
        IReadOnlyCollection<NotificationChannel> channels,
        Guid? organizationId,
        CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
        {
            return;
        }

        var users = await userRepository.ListByIdsAsync(userIds, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var signalled = new List<Guid>();

        foreach (var user in users.Where(u => u.IsActive))
        {
            foreach (var channel in channels.Distinct().Where(c => CanReach(c, user)))
            {
                await notificationRepository.AddAsync(
                    Notification.Create(user.Id, channel, message, organizationId, now), cancellationToken);

                if (channel == NotificationChannel.InApp)
                {
                    signalled.Add(user.Id);
                }
            }
        }

        if (signalled.Count > 0)
        {
            unitOfWork.AfterCommit(() => notificationSignal.NotificationsChangedAsync(signalled));
        }
    }

    private bool CanReach(NotificationChannel channel, User user)
    {
        if (channel == NotificationChannel.InApp)
        {
            return true;
        }

        var sender = senders.SingleOrDefault(s => s.Channel == channel)
            ?? throw new InvalidOperationException($"No sender is registered for the {channel} channel");

        return sender.CanReach(user);
    }
}
