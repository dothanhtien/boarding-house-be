namespace BoardingHouse.Application.Services.Tasks;

public interface ITaskSynchronizer
{
    // kind = null syncs every provider
    Task<TaskSyncResult> SyncAsync(
        Guid organizationId, string? kind, DateOnly today, CancellationToken cancellationToken = default);

    // After a committed business write: syncs one kind as the system actor and never throws
    Task TrySyncAsync(Guid organizationId, string kind, CancellationToken cancellationToken = default);
}

public sealed record TaskSyncResult(int Created, int Resolved, int FailedKinds);
