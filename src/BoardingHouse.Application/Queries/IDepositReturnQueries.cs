using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.DepositReturns;

namespace BoardingHouse.Application.Queries;

public interface IDepositReturnQueries
{
    Task<PagedResult<DepositReturnResponse>> SearchAsync(
        DepositReturnListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default);

    Task<DepositReturnDetailResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default);
}
