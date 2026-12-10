using System.Linq.Expressions;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Domain.Organizations;

namespace BoardingHouse.Application.Repositories;

public interface IOrganizationRepository : IRepository<Organization>
{
    Task<Organization?> GetAggregateForUpdateAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Organization?> GetByIdWithMembersAsync(Guid id, CancellationToken cancellationToken = default);
    Task<PagedResult<Organization>> SearchAsync(
        bool? isActive,
        string? search,
        PageRequest pageRequest,
        Expression<Func<Organization, object>> sortField,
        SortOrder sortOrder,
        CancellationToken cancellationToken = default);
}
