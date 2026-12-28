using BoardingHouse.Application.Repositories;

namespace BoardingHouse.Application.Jobs;

// Unread and failed notifications are kept on purpose
public class PurgeOldNotificationsJob(
    INotificationRepository notificationRepository, ILogger<PurgeOldNotificationsJob> logger)
{
    public static readonly TimeSpan ReadRetention = TimeSpan.FromDays(90);
    public static readonly TimeSpan SentRetention = TimeSpan.FromDays(30);

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var read = await notificationRepository.DeleteReadBeforeAsync(now - ReadRetention, cancellationToken);
        var sent = await notificationRepository.DeleteSentBeforeAsync(now - SentRetention, cancellationToken);

        logger.LogInformation("Purge old notifications finished: {Read} read, {Sent} sent", read, sent);
    }
}
