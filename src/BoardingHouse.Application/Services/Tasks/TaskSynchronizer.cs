using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.Services.Tasks;

public class TaskSynchronizer(
    IEnumerable<ITaskProvider> providers,
    ITaskRepository taskRepository,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<TaskSynchronizer> logger) : ITaskSynchronizer
{
    public async Task<TaskSyncResult> SyncAsync(
        Guid organizationId, string? kind, DateOnly today, CancellationToken cancellationToken = default)
    {
        var created = 0;
        var resolved = 0;
        var failed = 0;

        foreach (var provider in providers.Where(p => kind is null || p.Kind == kind))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var (kindCreated, kindResolved) = await SyncKindAsync(organizationId, provider, today, cancellationToken);
                created += kindCreated;
                resolved += kindResolved;
            }
            catch (UniqueConstraintViolationException ex)
                when (ex.ConstraintName == UniqueIndexNames.TaskOrganizationIdSourceKey)
            {
                // A concurrent sync of the same kind inserted the task first; the next run converges
                failed++;
                logger.LogWarning(
                    "Task sync lost a race ({OrganizationId}, {Kind})", organizationId, provider.Kind);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                logger.LogError(ex, "Task sync failed ({OrganizationId}, {Kind})", organizationId, provider.Kind);
            }
            finally
            {
                unitOfWork.DiscardChanges();
            }
        }

        return new TaskSyncResult(created, resolved, failed);
    }

    public async Task TrySyncAsync(Guid organizationId, string kind, CancellationToken cancellationToken = default)
    {
        var wasSystemActor = currentUserAccessor.IsSystemActor;
        // The tasks change because of the data, not because of the staff member whose request triggered the sync
        currentUserAccessor.IsSystemActor = true;

        try
        {
            await SyncAsync(organizationId, kind, DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Task sync after a write failed ({OrganizationId}, {Kind})", organizationId, kind);
        }
        finally
        {
            currentUserAccessor.IsSystemActor = wasSystemActor;
        }
    }

    private Task<(int Created, int Resolved)> SyncKindAsync(
        Guid organizationId, ITaskProvider provider, DateOnly today, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var existing = (await taskRepository.ListOpenSystemForUpdateAsync(organizationId, provider.Kind, ct))
                .ToDictionary(t => t.SourceKey!);
            // Read after the lock: a concurrent sync that resolved a task has committed by now, so its data is seen
            // and the task is not created again
            var open = await provider.ListOpenAsync(organizationId, today, ct);
            var now = DateTimeOffset.UtcNow;
            var created = 0;

            foreach (var details in open.DistinctBy(d => d.SourceKey))
            {
                if (existing.Remove(details.SourceKey, out var task))
                {
                    task.Refresh(details);
                }
                else
                {
                    await taskRepository.AddAsync(TaskItem.CreateSystem(organizationId, details, now), ct);
                    created++;
                }
            }

            foreach (var task in existing.Values)
            {
                task.Resolve(now);
            }

            return (created, existing.Count);
        }, cancellationToken);
}
