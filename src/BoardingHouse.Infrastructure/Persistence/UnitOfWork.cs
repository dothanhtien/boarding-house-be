using BoardingHouse.Application.Events;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Persistence;

public class UnitOfWork(
    AppDbContext context,
    IDomainEventDispatcher domainEventDispatcher,
    ILogger<UnitOfWork> logger) : IUnitOfWork
{
    private readonly List<Func<Task>> _afterCommit = [];

    public bool HasActiveTransaction => context.Database.CurrentTransaction is not null;

    public bool HasPendingChanges => context.ChangeTracker.HasChanges();

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        if (HasActiveTransaction)
        {
            return await SaveAsync(cancellationToken);
        }

        int saved;
        try
        {
            saved = await SaveAsync(cancellationToken);
        }
        catch
        {
            _afterCommit.Clear();
            throw;
        }

        await RunAfterCommitActionsAsync();
        return saved;
    }

    private async Task<int> SaveAsync(CancellationToken cancellationToken)
    {
        await DispatchDomainEventsAsync(cancellationToken);

        try
        {
            return await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            throw ex.ToPersistenceException();
        }
    }

    public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
    {
        if (HasActiveTransaction)
        {
            var nestedResult = await operation(cancellationToken);
            await SaveChangesAsync(cancellationToken);
            return nestedResult;
        }

        T result;
        try
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            result = await operation(cancellationToken);
            await SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            _afterCommit.Clear();
            throw;
        }

        await RunAfterCommitActionsAsync();
        return result;
    }

    public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) =>
        ExecuteInTransactionAsync(async ct =>
        {
            await operation(ct);
            return true;
        }, cancellationToken);

    public void DiscardChanges()
    {
        context.ChangeTracker.Clear();

        // Inside a transaction, what was saved before this call still commits: its actions stay
        if (!HasActiveTransaction)
        {
            _afterCommit.Clear();
        }
    }

    public void AfterCommit(Func<Task> action) => _afterCommit.Add(action);

    private async Task RunAfterCommitActionsAsync()
    {
        // Cleared first: an action may save through this unit of work, which would run the list again
        var actions = _afterCommit.ToArray();
        _afterCommit.Clear();

        foreach (var action in actions)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "An action to run after the commit failed");
            }
        }
    }

    // Before the save, so what a handler changes commits or rolls back with the change that raised the event
    private async Task DispatchDomainEventsAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var domainEvents = context.ChangeTracker.Entries<Entity>()
                .SelectMany(entry => entry.Entity.PullDomainEvents())
                .ToList();

            if (domainEvents.Count == 0)
            {
                return;
            }

            await domainEventDispatcher.DispatchAsync(domainEvents, cancellationToken);
        }
    }
}
