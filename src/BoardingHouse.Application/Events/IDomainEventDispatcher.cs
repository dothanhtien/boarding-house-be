using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.Events;

public interface IDomainEventDispatcher
{
    Task DispatchAsync(IReadOnlyList<IDomainEvent> domainEvents, CancellationToken cancellationToken);
}
