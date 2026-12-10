using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;

namespace BoardingHouse.Infrastructure.Repositories;

public class OrganizationRepository(AppDbContext context)
    : Repository<Organization>(context), IOrganizationRepository
{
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

    public Task<Organization?> GetByIdWithMembersAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Organizations
            .AsNoTracking()
            .Include(o => o.Members.OrderBy(m => m.CreatedAt))
                .ThenInclude(m => m.User)
            .Include(o => o.Members.OrderBy(m => m.CreatedAt))
                .ThenInclude(m => m.Role)
            .FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public async Task<PagedResult<Organization>> SearchAsync(
        bool? isActive,
        string? search,
        PageRequest pageRequest,
        Expression<Func<Organization, object>> sortField,
        SortOrder sortOrder,
        CancellationToken cancellationToken = default)
    {
        var organizations = Context.Organizations.AsQueryable();

        if (isActive is not null)
        {
            organizations = organizations.Where(o => o.IsActive == isActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = LikePattern.Contains(search.Trim());
            organizations = organizations.Where(o => EF.Functions.ILike(o.Name, pattern, LikePattern.EscapeCharacter));
        }

        return await organizations.ToPagedResultAsync(pageRequest, sortField, sortOrder, cancellationToken);
    }
}
