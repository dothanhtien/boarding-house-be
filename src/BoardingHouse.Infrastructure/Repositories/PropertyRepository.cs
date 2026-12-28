using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class PropertyRepository(AppDbContext context) : Repository<Property>(context), IPropertyRepository
{
    public Task<Property?> GetByIdForShareAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Properties.FromSql($"SELECT * FROM properties WHERE id = {id} FOR SHARE").FirstOrDefaultAsync(cancellationToken);

    public Task<Property?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Properties.FromSql($"SELECT * FROM properties WHERE id = {id} FOR UPDATE").FirstOrDefaultAsync(cancellationToken);

    public Task<Property?> GetByLeaseIdAsync(Guid leaseId, CancellationToken cancellationToken = default) =>
        Context.Leases
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(l => l.Id == leaseId)
            .Select(l => l.Room!.Property)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Guid?> GetOrganizationIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Properties
            .Where(p => p.Id == id)
            .Select(p => (Guid?)p.OrganizationId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> ExistsByOrganizationIdAsync(Guid organizationId, CancellationToken cancellationToken = default) =>
        Context.Properties.AnyAsync(p => p.OrganizationId == organizationId, cancellationToken);
}
