using BoardingHouse.Application.DTOs.Roles;

namespace BoardingHouse.Application.Queries;

public interface IRoleQueries
{
    Task<List<RoleResponse>> ListAsync(CancellationToken cancellationToken = default);
}
