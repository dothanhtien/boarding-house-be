using BoardingHouse.Application.Common;
using BoardingHouse.Domain.Properties;

namespace BoardingHouse.Application.Repositories;

public interface IRoomRepository : IRepository<Room>
{
    Task<Room?> GetAggregateAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Room?> GetByIdWithPropertyAsync(Guid id, CancellationToken cancellationToken = default);
    Task<EntityWithOrganizationId<Room>?> GetByIdWithOrganizationIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<EntityWithOrganizationId<Room>?> GetByIdWithOrganizationIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default);
    Task<EntityWithOrganizationId<Room>?> GetAggregateForUpdateAsync(Guid id, CancellationToken cancellationToken = default);
    Task<EntityWithOrganizationId<Room>?> GetByIdWithOrganizationIdForShareAsync(Guid id, CancellationToken cancellationToken = default);
    Task<bool> ExistsByPropertyIdAsync(Guid propertyId, CancellationToken cancellationToken = default);
}
