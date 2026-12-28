using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.TenantProfiles;
using BoardingHouse.Application.DTOs.Tenants;

namespace BoardingHouse.Application.Queries;

public interface ITenantQueries
{
    Task<TenantResponse?> GetAsync(Guid userId, IReadOnlySet<Guid>? allowedOrganizationIds, CancellationToken cancellationToken = default);

    Task<PagedResult<TenantListItemResponse>> SearchAsync(
        TenantListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        DateOnly today,
        CancellationToken cancellationToken = default);

    Task<TenantProfileResponse?> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default);
}
