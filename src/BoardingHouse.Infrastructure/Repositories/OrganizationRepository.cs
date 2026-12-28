using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class OrganizationRepository(AppDbContext context)
    : Repository<Organization>(context), IOrganizationRepository
{
    public Task<Organization?> GetByIdForShareAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Organizations.FromSql($"SELECT * FROM organizations WHERE id = {id} FOR SHARE").FirstOrDefaultAsync(cancellationToken);

    public async Task<Organization?> GetAggregateForUpdateAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var organization = await Context.Organizations
            .FromSql($"SELECT * FROM organizations WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (organization is null)
        {
            return null;
        }

        await Context.Entry(organization).Collection(o => o.Members).LoadAsync(cancellationToken);

        return organization;
    }

    public Task<bool> ExistsOwnedByUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Context.Organizations.AnyAsync(
            o => o.Members.Any(m => m.UserId == userId && m.Role!.Slug == RoleSlugs.OrganizationAdmin), cancellationToken);

    public Task<List<Guid>> ListIdsAsync(CancellationToken cancellationToken = default) =>
        Context.Organizations.Select(o => o.Id).ToListAsync(cancellationToken);

    public Task<List<Guid>> ListActiveIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
        Context.Organizations.Where(o => ids.Contains(o.Id) && o.IsActive).Select(o => o.Id).ToListAsync(cancellationToken);

    // Members of a deleted organization are dropped by its soft-delete filter, applied through the join
    public Task<List<(Guid OrganizationId, Guid RoleId)>> GetActiveMembershipsByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Context.OrganizationMembers
            .Where(m => m.UserId == userId && m.Role!.IsActive && m.Organization!.IsActive)
            .Select(m => new ValueTuple<Guid, Guid>(m.OrganizationId, m.RoleId))
            .ToListAsync(cancellationToken);

    public Task<bool> IsActiveMemberAsync(Guid organizationId, Guid userId, CancellationToken cancellationToken = default) =>
        Context.OrganizationMembers.AnyAsync(
            m => m.OrganizationId == organizationId && m.UserId == userId && m.Role!.IsActive && m.User!.IsActive,
            cancellationToken);
}
