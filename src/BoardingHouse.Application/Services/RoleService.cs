using BoardingHouse.Application.DTOs.Roles;
using BoardingHouse.Application.Queries;

namespace BoardingHouse.Application.Services;

public class RoleService(IRoleQueries roleQueries) : IRoleService
{
    public Task<List<RoleResponse>> GetAllAsync(CancellationToken cancellationToken = default) =>
        roleQueries.ListAsync(cancellationToken);
}
