using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Leases;

namespace BoardingHouse.Application.Queries;

public interface ILeaseQueries
{
    Task<PagedResult<LeaseResponse>> SearchAsync(
        LeaseListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default);
    Task<LeaseResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task<List<LeaseStatusHistoryResponse>> ListStatusHistoriesAsync(Guid leaseId, CancellationToken cancellationToken = default);
    Task<List<LeaseUtilityServiceResponse>> ListUtilityServicesAsync(Guid leaseId, CancellationToken cancellationToken = default);
    Task<LeaseUtilityServiceResponse?> GetUtilityServiceAsync(
        Guid leaseId, Guid serviceId, CancellationToken cancellationToken = default);
}
