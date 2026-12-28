using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Properties;

namespace BoardingHouse.Application.Queries;

public interface IPropertyQueries
{
    Task<PagedResult<PropertyResponse>> SearchAsync(
        PropertyListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default);

    Task<PropertyResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<List<PropertyLookupResponse>> LookupActiveAsync(Guid organizationId, CancellationToken cancellationToken = default);
}
