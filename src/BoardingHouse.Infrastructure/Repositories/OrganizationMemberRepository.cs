using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class OrganizationMemberRepository(AppDbContext context) : IOrganizationMemberRepository
{
    public Task<List<(Guid OrganizationId, Guid RoleId)>> GetActiveMembershipsByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        context.OrganizationMembers
            .Where(m => m.UserId == userId && m.Role!.IsActive)
            .Select(m => new ValueTuple<Guid, Guid>(m.OrganizationId, m.RoleId))
            .ToListAsync(cancellationToken);

    public Task<bool> IsActiveMemberAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default) =>
        context.OrganizationMembers.AnyAsync(
            m => m.OrganizationId == organizationId && m.UserId == userId && m.Role!.IsActive && m.User!.IsActive,
            cancellationToken);
}
