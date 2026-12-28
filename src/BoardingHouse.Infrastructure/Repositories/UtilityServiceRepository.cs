using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class UtilityServiceRepository(AppDbContext context) : Repository<UtilityService>(context), IUtilityServiceRepository
{
    public Task<UtilityService?> GetByIdForShareAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.UtilityServices
            .FromSql($"SELECT * FROM utility_services WHERE id = {id} FOR SHARE")
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<UtilityService>> ListByIdsForShareAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
        Context.UtilityServices
            .FromSql($"SELECT * FROM utility_services WHERE id = ANY({ids.ToArray()}) FOR SHARE")
            .ToListAsync(cancellationToken);

    public Task<Guid?> GetOrganizationIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.UtilityServices
            .Where(s => s.Id == id)
            .Select(s => (Guid?)s.Property!.OrganizationId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<EntityWithOrganizationId<UtilityService>?> GetByIdWithOrganizationIdForUpdateAsync(
        Guid id, CancellationToken cancellationToken = default) =>
        Context.UtilityServices
            .FromSql($"SELECT * FROM utility_services WHERE id = {id} FOR UPDATE")
            .Select(s => new EntityWithOrganizationId<UtilityService>(s, s.Property!.OrganizationId))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<UtilityService>> ListByPropertyIdForUpdateAsync(Guid propertyId, CancellationToken cancellationToken = default) =>
        Context.UtilityServices
            .FromSql($"SELECT * FROM utility_services WHERE property_id = {propertyId} FOR UPDATE")
            .ToListAsync(cancellationToken);

    public Task<List<UtilityService>> ListMeterServicesOfRoomAsync(Guid roomId, CancellationToken cancellationToken = default) =>
        MeterQueries.Of(Context, Context.Rooms.Where(r => r.Id == roomId))
            .Select(m => m.Service)
            .AsNoTracking()
            .OrderBy(s => s.Name)
            .ToListAsync(cancellationToken);
}
