using BoardingHouse.Domain.Properties;

namespace BoardingHouse.Application.Repositories;

public interface IPropertyRepository : IRepository<Property>
{
    Task<Property?> GetByIdForShareAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Property?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Property?> GetByLeaseIdAsync(Guid leaseId, CancellationToken cancellationToken = default);

    Task<Guid?> GetOrganizationIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> ExistsByOrganizationIdAsync(Guid organizationId, CancellationToken cancellationToken = default);
}
