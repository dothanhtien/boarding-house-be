using Microsoft.Extensions.Options;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Services.Notifications;

public sealed class EmailNotificationSender(
    IMessageDispatcher messageDispatcher,
    IOptions<EmailOptions> emailOptions,
    IOptions<AppOptions> appOptions) : INotificationChannelSender
{
    public NotificationChannel Channel => NotificationChannel.Email;

    public bool IsEnabled => emailOptions.Value.Mode != EmailMode.Disabled;

    public bool CanReach(User user) => user.CanReceiveEmail;

    public Task<MessageDeliveryResult> SendAsync(
        Notification notification, User recipient, CancellationToken cancellationToken = default) =>
        messageDispatcher.SendEmailAsync(
            NotificationEmailTemplate.Build(
                recipient.Email!, notification, NotificationLinks.Build(appOptions.Value.PortalBaseUrl, notification)),
            MessageKind.Notification,
            recipient.Id,
            notification.Id,
            cancellationToken);
}
