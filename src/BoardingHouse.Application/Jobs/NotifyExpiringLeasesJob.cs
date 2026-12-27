using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Jobs;

// Safe to re-run: the notice's unique index also rolls back duplicate notifications
public class NotifyExpiringLeasesJob(
    ILeaseExpiryNoticeRepository noticeRepository,
    ILeaseRepository leaseRepository,
    INotificationRecipientQueries recipientQueries,
    INotificationPublisher notificationPublisher,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<NotifyExpiringLeasesJob> logger)
{
    private static readonly NotificationChannel[] Channels = [NotificationChannel.InApp, NotificationChannel.Email];

    public Task RunAsync(CancellationToken cancellationToken = default) =>
        RunAsync(DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);

    public async Task RunAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        currentUserAccessor.IsSystemActor = true;

        var leaseIds = await noticeRepository.ListLeaseIdsToNotifyAsync(today, cancellationToken);
        var notified = 0;
        var failed = 0;

        foreach (var leaseId in leaseIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (await TryNotifyAsync(leaseId, today, cancellationToken))
                {
                    notified++;
                }
            }
            catch (UniqueConstraintViolationException ex)
                when (ex.ConstraintName == UniqueIndexNames.LeaseExpiryNoticeLeaseIdEndDateDaysBefore)
            {
                logger.LogInformation("Lease expiry already notified by another run ({LeaseId})", leaseId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                logger.LogError(ex, "Notify expiring lease failed ({LeaseId})", leaseId);
            }
            finally
            {
                unitOfWork.DiscardChanges();
            }
        }

        logger.LogInformation(
            "Notify expiring leases finished: {Notified} notified, {Skipped} skipped, {Failed} failed",
            notified, leaseIds.Count - notified - failed, failed);
    }

    private Task<bool> TryNotifyAsync(Guid leaseId, DateOnly today, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var lease = await leaseRepository.GetAggregateForUpdateAsync(leaseId, ct);
            if (lease is not { Status: LeaseStatus.Active, EndDate: { } endDate }
                || LeaseExpiryNotice.MilestoneFor(endDate, today) is not { } milestone
                || await leaseRepository.ExistsByPreviousLeaseIdAsync(leaseId, cancellationToken: ct))
            {
                return false;
            }

            var adminIds = await recipientQueries.ListOrganizationAdminIdsAsync(lease.OrganizationId, ct);
            var representativeIds = await recipientQueries.ListRepresentativeIdsAsync(leaseId, ct);
            if (adminIds.Count == 0 && representativeIds.Count == 0)
            {
                return false;
            }

            var room = await recipientQueries.GetRoomOfLeaseAsync(leaseId, ct);

            await notificationPublisher.PublishAsync(
                adminIds,
                LeaseMessages.ExpiringForManagers(lease, endDate, room, today),
                Channels,
                lease.OrganizationId,
                ct);
            await notificationPublisher.PublishAsync(
                representativeIds,
                LeaseMessages.ExpiringForTenant(lease, endDate, room, today),
                Channels,
                lease.OrganizationId,
                ct);

            await noticeRepository.AddAsync(
                LeaseExpiryNotice.Record(leaseId, endDate, milestone, DateTimeOffset.UtcNow), ct);

            return true;
        }, cancellationToken);
}
