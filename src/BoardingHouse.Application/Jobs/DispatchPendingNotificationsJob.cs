using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Jobs;

// Claims, commits, then sends: no lock is held while waiting for SMTP
public class DispatchPendingNotificationsJob(
    IEnumerable<INotificationChannelSender> senders,
    INotificationRepository notificationRepository,
    IUserRepository userRepository,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<DispatchPendingNotificationsJob> logger)
{
    // Kept low: a long run holds back the verification and password reset mails
    public const int MaxPerRun = 30;

    public const string UnreachableError = "The user was deactivated or can no longer be reached through this channel";

    // Gmail blocks an account over its quota for up to 24 hours
    public static readonly TimeSpan QuotaDelay = TimeSpan.FromDays(1);

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        currentUserAccessor.IsSystemActor = true;

        foreach (var sender in senders.Where(s => s.IsEnabled))
        {
            await DispatchAsync(sender, cancellationToken);
        }
    }

    private async Task DispatchAsync(INotificationChannelSender sender, CancellationToken cancellationToken)
    {
        var sent = 0;
        var failed = 0;

        for (var i = 0; i < MaxPerRun; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var (notification, recipient) = await ClaimNextAsync(sender, cancellationToken);
            if (notification is null)
            {
                break;
            }

            if (recipient is null)
            {
                failed++;
                continue;
            }

            var result = await SendAsync(sender, notification, recipient, cancellationToken);
            await TryRecordAsync(notification.Id, result);

            if (result.Outcome == MessageDeliveryOutcome.Sent)
            {
                sent++;
                continue;
            }

            failed++;
            if (result.Outcome == MessageDeliveryOutcome.QuotaExceeded)
            {
                var now = DateTimeOffset.UtcNow;
                await notificationRepository.PostponeDueAsync(sender.Channel, now, now + QuotaDelay, CancellationToken.None);
                logger.LogWarning("{Channel} quota reached: pending notifications wait until tomorrow", sender.Channel);
                break;
            }
        }

        if (sent + failed > 0)
        {
            logger.LogInformation(
                "Dispatch {Channel} notifications finished: {Sent} sent, {Failed} failed", sender.Channel, sent, failed);
        }
    }

    private async Task<(Notification? Notification, User? Recipient)> ClaimNextAsync(
        INotificationChannelSender sender, CancellationToken cancellationToken)
    {
        try
        {
            return await unitOfWork.ExecuteInTransactionAsync<(Notification?, User?)>(async ct =>
            {
                var now = DateTimeOffset.UtcNow;
                var notification = await notificationRepository.GetNextDueForUpdateAsync(sender.Channel, now, ct);
                if (notification is null)
                {
                    return (null, null);
                }

                var user = await userRepository.GetByIdAsync(notification.UserId, ct);
                if (user is not { IsActive: true } || !sender.CanReach(user))
                {
                    notification.GiveUp(UnreachableError);
                    return (notification, null);
                }

                notification.Claim(now);
                return (notification, user);
            }, cancellationToken);
        }
        finally
        {
            unitOfWork.DiscardChanges();
        }
    }

    private async Task<MessageDeliveryResult> SendAsync(
        INotificationChannelSender sender, Notification notification, User recipient, CancellationToken cancellationToken)
    {
        try
        {
            return await sender.SendAsync(notification, recipient, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Sending notification failed ({NotificationId})", notification.Id);
            return MessageDeliveryResult.Failed(ex.Message);
        }
    }

    // Not cancellable: the mail has left, losing its result would send it twice
    private async Task TryRecordAsync(Guid notificationId, MessageDeliveryResult result)
    {
        try
        {
            await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var notification = await notificationRepository.GetForUpdateAsync(notificationId, ct);
                if (notification is not { DeliveryStatus: NotificationDeliveryStatus.Pending })
                {
                    return;
                }

                var now = DateTimeOffset.UtcNow;
                switch (result.Outcome)
                {
                    case MessageDeliveryOutcome.Sent:
                        notification.MarkSent(now);
                        break;
                    case MessageDeliveryOutcome.QuotaExceeded:
                        notification.Postpone(result.Error!, now + QuotaDelay);
                        break;
                    default:
                        notification.MarkFailed(result.Error ?? result.Outcome.ToString(), now);
                        break;
                }
            }, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Recording the result of notification {NotificationId} failed ({Outcome})", notificationId, result.Outcome);
        }
        finally
        {
            unitOfWork.DiscardChanges();
        }
    }
}
