using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Infrastructure.Persistence;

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

    public Task<List<Guid>> ListIdsAsync(CancellationToken cancellationToken = default) =>
        Context.Organizations.Select(o => o.Id).ToListAsync(cancellationToken);
}
