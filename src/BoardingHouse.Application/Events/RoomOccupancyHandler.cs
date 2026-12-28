using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Properties;

namespace BoardingHouse.Application.Events;

// A room is OCCUPIED while it has an active lease
public class RoomOccupancyHandler(IRoomRepository roomRepository)
    : IDomainEventHandler<LeaseActivated>, IDomainEventHandler<LeaseEnded>
{
    public async Task HandleAsync(LeaseActivated domainEvent, CancellationToken cancellationToken) =>
        (await LoadAsync(domainEvent.RoomId, domainEvent.LeaseId, cancellationToken)).MarkOccupied();

    public async Task HandleAsync(LeaseEnded domainEvent, CancellationToken cancellationToken) =>
        (await LoadAsync(domainEvent.RoomId, domainEvent.LeaseId, cancellationToken)).MarkAvailable();

    // Lease flows lock the room before the lease: the query then returns the tracked room
    private async Task<Room> LoadAsync(Guid roomId, Guid leaseId, CancellationToken cancellationToken) =>
        (await roomRepository.GetByIdWithOrganizationIdForUpdateAsync(roomId, cancellationToken))?.Entity
            ?? throw new InvalidOperationException($"Room '{roomId}' of lease '{leaseId}' not found");
}
