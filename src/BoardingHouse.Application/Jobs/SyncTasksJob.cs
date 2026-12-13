using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Tasks;

namespace BoardingHouse.Application.Jobs;

/// <summary>
/// Brings every organization's system tasks in line with the business data (one transaction per organization and
/// kind, see <c>TaskSynchronizer</c>). Scheduled every 15 minutes by <c>RecurringJobRegistry</c>
/// (Infrastructure); safe to re-run — the sync only converges.
/// </summary>
public class SyncTasksJob(
    IOrganizationRepository organizationRepository,
    ITaskSynchronizer taskSynchronizer,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<SyncTasksJob> logger)
{
    public Task RunAsync(CancellationToken cancellationToken = default) =>
        RunAsync(DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);

    public async Task RunAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        currentUserAccessor.IsSystemActor = true;

        var organizationIds = await organizationRepository.ListIdsAsync(cancellationToken);

        var created = 0;
        var resolved = 0;
        var failed = 0;

        foreach (var organizationId in organizationIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var result = await taskSynchronizer.SyncAsync(organizationId, kind: null, today, cancellationToken);
            created += result.Created;
            resolved += result.Resolved;
            failed += result.FailedKinds;
        }

        logger.LogInformation(
            "Sync tasks finished: {Organizations} organizations, {Created} created, {Resolved} resolved, {Failed} kinds failed",
            organizationIds.Count, created, resolved, failed);
    }
}
