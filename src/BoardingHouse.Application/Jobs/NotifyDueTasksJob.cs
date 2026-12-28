using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.Jobs;

// Safe to re-run: the notice's unique index also rolls back duplicate notifications
public class NotifyDueTasksJob(
    ITaskNoticeRepository noticeRepository,
    ITaskRepository taskRepository,
    IOrganizationRepository organizationRepository,
    INotificationRecipientQueries recipientQueries,
    INotificationPublisher notificationPublisher,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<NotifyDueTasksJob> logger)
{
    public Task RunAsync(CancellationToken cancellationToken = default) =>
        RunAsync(DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);

    public async Task RunAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        currentUserAccessor.IsSystemActor = true;

        var taskIds = await noticeRepository.ListTaskIdsToNotifyAsync(today, cancellationToken);
        var notified = 0;
        var failed = 0;

        foreach (var taskId in taskIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (await TryNotifyAsync(taskId, today, cancellationToken))
                {
                    notified++;
                }
            }
            catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueIndexNames.TaskNoticeTaskIdKindDueDate)
            {
                logger.LogInformation("Due task already notified by another run ({TaskId})", taskId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                logger.LogError(ex, "Notify due task failed ({TaskId})", taskId);
            }
            finally
            {
                unitOfWork.DiscardChanges();
            }
        }

        logger.LogInformation(
            "Notify due tasks finished: {Notified} notified, {Skipped} skipped, {Failed} failed",
            notified, taskIds.Count - notified - failed, failed);
    }

    private Task<bool> TryNotifyAsync(Guid taskId, DateOnly today, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var task = await taskRepository.GetForUpdateAsync(taskId, ct);
            if (task is not { IsOpen: true, DueDate: { } dueDate }
                || task.IsSnoozed(today)
                || TaskNotice.KindFor(dueDate, task.SnoozedUntil, today) is not { } kind)
            {
                return false;
            }

            var recipientIds = await ListRecipientIdsAsync(task, ct);
            if (recipientIds.Count == 0)
            {
                return false;
            }

            var room = task.RoomId is { } roomId ? await recipientQueries.GetRoomAsync(roomId, ct) : null;

            await notificationPublisher.PublishAsync(
                recipientIds,
                TaskMessages.Due(task, kind, room),
                [NotificationChannel.InApp],
                task.OrganizationId,
                ct);
            await noticeRepository.AddAsync(TaskNotice.Record(taskId, kind, dueDate, DateTimeOffset.UtcNow), ct);

            return true;
        }, cancellationToken);

    // An assignee who left the organization can no longer open the task
    private async Task<IReadOnlyCollection<Guid>> ListRecipientIdsAsync(TaskItem task, CancellationToken cancellationToken) =>
        task.AssigneeId is { } assigneeId
        && await organizationRepository.IsActiveMemberAsync(task.OrganizationId, assigneeId, cancellationToken)
            ? [assigneeId]
            : await recipientQueries.ListOrganizationAdminIdsAsync(task.OrganizationId, cancellationToken);
}
