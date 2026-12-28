using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.DTOs.Roles;
using BoardingHouse.Application.Queries;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Queries;

public class RoleQueries(AppDbContext context) : IRoleQueries
{
    public Task<List<RoleResponse>> ListAsync(CancellationToken cancellationToken = default) =>
        context.Roles
            .AsNoTracking()
            .Select(r => new RoleResponse
            {
                Id = r.Id,
                Name = r.Name,
                Slug = r.Slug,
                Description = r.Description,
                IsActive = r.IsActive
            })
            .ToListAsync(cancellationToken);
}
