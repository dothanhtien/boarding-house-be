namespace BoardingHouse.Application.Services.Tasks;

public interface ITaskSynchronizer
{
    // kind = null syncs every provider
    Task<TaskSyncResult> SyncAsync(
        Guid organizationId, string? kind, DateOnly today, CancellationToken cancellationToken = default);

    // After a committed business write: syncs one kind as the system actor and never throws. No cancellation token:
    // the write is already saved, so a caller that went away must not turn it into an error or leave the tasks stale
    Task TrySyncAsync(Guid organizationId, string kind);
}

public sealed record TaskSyncResult(int Created, int Resolved, int FailedKinds);
