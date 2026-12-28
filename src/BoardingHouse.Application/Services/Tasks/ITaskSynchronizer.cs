namespace BoardingHouse.Application.Services.Tasks;

public interface ITaskSynchronizer
{
    // kind = null syncs every provider
    Task<TaskSyncResult> SyncAsync(
        Guid organizationId, string? kind, DateOnly today, CancellationToken cancellationToken = default);

    // Never throws, and takes no cancellation token: the write is already saved, so a caller that went away must not
    // turn it into an error or leave the tasks stale
    Task TrySyncAsync(Guid organizationId, string kind);

    // Every kind, only the tasks of one room; never throws, like TrySyncAsync
    Task TrySyncRoomAsync(Guid organizationId, Guid roomId);
}

public sealed record TaskSyncResult(int Created, int Resolved, int FailedKinds);
