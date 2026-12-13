using BoardingHouse.Application.Common;
using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Application.Repositories;

public interface IUtilityServiceRepository : IRepository<UtilityService>
{
    Task<UtilityService?> GetByIdForShareAsync(Guid id, CancellationToken cancellationToken = default);
    Task<List<UtilityService>> ListByIdsForShareAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);
    Task<Guid?> GetOrganizationIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<EntityWithOrganizationId<UtilityService>?> GetByIdWithOrganizationIdForUpdateAsync(
        Guid id, CancellationToken cancellationToken = default);
    Task<List<UtilityService>> ListByPropertyIdForUpdateAsync(Guid propertyId, CancellationToken cancellationToken = default);
    Task<List<UtilityService>> ListMeteredServicesByPropertyIdAsync(
        Guid propertyId, CancellationToken cancellationToken);
}
