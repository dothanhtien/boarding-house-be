using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Services.Notifications;

public interface INotificationChannelSender
{
    NotificationChannel Channel { get; }

    bool IsEnabled { get; }

    bool CanReach(User user);

    Task<MessageDeliveryResult> SendAsync(
        Notification notification, User recipient, CancellationToken cancellationToken = default);
}
