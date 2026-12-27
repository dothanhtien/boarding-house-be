namespace BoardingHouse.Application.Persistence;

public interface IUnitOfWork
{
    bool HasActiveTransaction { get; }
    bool HasPendingChanges { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default);

    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default);

    void DiscardChanges();

    // Only for what may be lost, like a realtime signal: a failure is logged, never thrown
    void AfterCommit(Func<Task> action);
}
