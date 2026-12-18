using BoardingHouse.Application.Events;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Persistence;

public class UnitOfWork(AppDbContext context, IDomainEventDispatcher domainEventDispatcher) : IUnitOfWork
{
    public bool HasActiveTransaction => context.Database.CurrentTransaction is not null;

    public bool HasPendingChanges => context.ChangeTracker.HasChanges();

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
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

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var result = await operation(cancellationToken);
        await SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) =>
        ExecuteInTransactionAsync(async ct =>
        {
            await operation(ct);
            return true;
        }, cancellationToken);

    public void DiscardChanges() => context.ChangeTracker.Clear();

    // Handlers run before the save, in the same SaveChanges (and transaction): what they change commits or rolls back
    // together with the change that raised the event. A handler may raise events of its own, hence the loop.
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
