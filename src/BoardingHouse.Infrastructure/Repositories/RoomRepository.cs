using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class RoomRepository(AppDbContext context) : Repository<Room>(context), IRoomRepository
{
    // Untracked: checks a rule before uploading files, outside the transaction that changes the room
    public Task<Room?> GetAggregateAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Rooms
            .AsNoTracking()
            .Include(r => r.Property)
            .Include(r => r.Amenities)
            .Include(r => r.Media).ThenInclude(m => m.MediaAsset)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<Room?> GetByIdWithPropertyAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Rooms
            .AsNoTracking()
            .Include(r => r.Property)
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<EntityWithOrganizationId<Room>?> GetByIdWithOrganizationIdAsync(
        Guid id, CancellationToken cancellationToken = default) =>
        Context.Rooms
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new EntityWithOrganizationId<Room>(r, r.Property!.OrganizationId))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<EntityWithOrganizationId<Room>?> GetByIdWithOrganizationIdForUpdateAsync(
        Guid id, CancellationToken cancellationToken = default) =>
        Context.Rooms
            .FromSql($"SELECT * FROM rooms WHERE id = {id} FOR UPDATE")
            .Select(r => new EntityWithOrganizationId<Room>(r, r.Property!.OrganizationId))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<EntityWithOrganizationId<Room>?> GetByIdWithOrganizationIdForShareAsync(
        Guid id, CancellationToken cancellationToken = default) =>
        Context.Rooms
            .FromSql($"SELECT * FROM rooms WHERE id = {id} FOR SHARE")
            .Select(r => new EntityWithOrganizationId<Room>(r, r.Property!.OrganizationId))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<EntityWithOrganizationId<Room>?> GetAggregateForUpdateAsync(
        Guid id, CancellationToken cancellationToken = default)
    {
        var locked = await GetByIdWithOrganizationIdForUpdateAsync(id, cancellationToken);
        if (locked is null)
        {
            return null;
        }

        var room = locked.Entity;

        await Context.Entry(room).Collection(r => r.Amenities).LoadAsync(cancellationToken);
        await Context.Entry(room).Collection(r => r.Media).Query().Include(m => m.MediaAsset).LoadAsync(cancellationToken);

        return locked;
    }

    public Task<bool> ExistsByPropertyIdAsync(Guid propertyId, CancellationToken cancellationToken = default) =>
        Context.Rooms.AnyAsync(r => r.PropertyId == propertyId, cancellationToken);
}
