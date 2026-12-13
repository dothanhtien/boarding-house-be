using BoardingHouse.Application.DTOs.Tenants;

namespace BoardingHouse.Application.Queries;

public interface ITenantQueries
{
    Task<TenantResponse?> GetAsync(Guid userId, IReadOnlySet<Guid>? allowedOrganizationIds, CancellationToken cancellationToken = default);
}
