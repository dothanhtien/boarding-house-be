using System.Diagnostics;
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
    IMessageDeliveryRepository messageDeliveryRepository,
    IUserRepository userRepository,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<DispatchPendingNotificationsJob> logger)
{
    // Kept low: a long run holds back the verification and password reset mails
    public const int MaxPerRun = 30;

    public const string UnreachableError = "The user was deactivated or can no longer be reached through this channel";
    public const string NoAttemptLeftError = "Tried too many times without a recorded result";

    // Below the one-minute schedule, so that slow sends do not pile up runs
    public TimeSpan MaxDuration { get; set; } = TimeSpan.FromSeconds(45);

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
        var elapsed = Stopwatch.StartNew();
        var sent = 0;
        var failed = 0;

        for (var i = 0; i < MaxPerRun && (i == 0 || elapsed.Elapsed < MaxDuration); i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var (notification, recipient) = await ClaimNextAsync(sender, cancellationToken);
            if (notification is null)
            {
                break;
            }

            if (recipient is null)
            {
                if (notification.DeliveryStatus == NotificationDeliveryStatus.Delivered)
                {
                    sent++;
                }
                else
                {
                    failed++;
                }

                continue;
            }

            var result = await SendAsync(sender, notification, recipient, cancellationToken);
            await TryRecordAsync(notification, result);

            if (result.Outcome == MessageDeliveryOutcome.Sent)
            {
                sent++;
                continue;
            }

            failed++;
            if (result is { Outcome: MessageDeliveryOutcome.ProviderUnavailable, RetryAfter: { } retryAfter })
            {
                var now = DateTimeOffset.UtcNow;
                await notificationRepository.PostponeDueAsync(sender.Channel, now, now + retryAfter, CancellationToken.None);
                logger.LogWarning(
                    "{Channel} provider unavailable: due notifications wait {RetryAfter}", sender.Channel, retryAfter);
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

                if (notification.AttemptCount > 0
                    && await messageDeliveryRepository.GetSentAtAsync(notification.Id, ct) is { } sentAt)
                {
                    notification.MarkSent(sentAt);
                    return (notification, null);
                }

                var user = await userRepository.GetByIdAsync(notification.UserId, ct);
                if (user is not { IsActive: true } || !sender.CanReach(user))
                {
                    notification.GiveUp(UnreachableError);
                    return (notification, null);
                }

                if (!notification.HasAttemptsLeft)
                {
                    notification.GiveUp(NoAttemptLeftError);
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
    private async Task TryRecordAsync(Notification claimed, MessageDeliveryResult result)
    {
        try
        {
            await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var notification = await notificationRepository.GetForUpdateAsync(claimed.Id, ct);
                if (notification is not { DeliveryStatus: NotificationDeliveryStatus.Pending })
                {
                    return;
                }

                // The claim expired and another run took over: only that the mail left still matters
                if (notification.NextAttemptAt != claimed.NextAttemptAt && result.Outcome != MessageDeliveryOutcome.Sent)
                {
                    return;
                }

                var now = DateTimeOffset.UtcNow;
                switch (result.Outcome)
                {
                    case MessageDeliveryOutcome.Sent:
                        notification.MarkSent(now);
                        break;
                    case MessageDeliveryOutcome.ProviderUnavailable:
                        notification.Postpone(result.Error!, now + result.RetryAfter!.Value);
                        break;
                    default:
                        notification.MarkFailed(result.Error ?? result.Outcome.ToString(), now);
                        break;
                }
            }, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Recording the result of notification {NotificationId} failed ({Outcome})", claimed.Id, result.Outcome);
        }
        finally
        {
            unitOfWork.DiscardChanges();
        }
    }
}
