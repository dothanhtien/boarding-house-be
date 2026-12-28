using BoardingHouse.Domain.Organizations;

namespace BoardingHouse.Application.Repositories;

public interface IOrganizationRepository : IRepository<Organization>
{
    Task<Organization?> GetByIdForShareAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Organization?> GetAggregateForUpdateAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> ExistsOwnedByUserAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<List<Guid>> ListIdsAsync(CancellationToken cancellationToken = default);

    Task<List<Guid>> ListActiveIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);

    Task<List<(Guid OrganizationId, Guid RoleId)>> GetActiveMembershipsByUserIdAsync(
        Guid userId, CancellationToken cancellationToken = default);

    Task<bool> IsActiveMemberAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default);
}
