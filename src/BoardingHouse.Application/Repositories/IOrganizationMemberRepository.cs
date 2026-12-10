using System.Linq.Expressions;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Domain.Organizations;

namespace BoardingHouse.Application.Repositories;

public interface IOrganizationMemberRepository
{
    Task<PagedResult<OrganizationMember>> SearchByOrganizationIdAsync(
        Guid organizationId,
        string? search,
        PageRequest pageRequest,
        Expression<Func<OrganizationMember, object>> sortField,
        SortOrder sortOrder,
        CancellationToken cancellationToken = default);
    Task<List<(Guid OrganizationId, Guid RoleId)>> GetActiveMembershipsByUserIdAsync(
        Guid userId, CancellationToken cancellationToken = default);
}
