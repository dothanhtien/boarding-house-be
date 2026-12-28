using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Users;

namespace BoardingHouse.Application.Queries;

public interface IUserQueries
{
    Task<PagedResult<UserResponse>> SearchAsync(UserListQuery query, DateOnly today, CancellationToken cancellationToken = default);

    Task<UserResponse?> GetAsync(Guid id, DateOnly today, CancellationToken cancellationToken = default);

    Task<Dictionary<Guid, List<UserTenantOrganizationResponse>>> GetTenantOrganizationsAsync(
        IReadOnlyCollection<Guid> userIds,
        DateOnly today,
        CancellationToken cancellationToken = default);
}
