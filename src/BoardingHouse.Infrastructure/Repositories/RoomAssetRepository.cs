using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class RoomAssetRepository(AppDbContext context) : Repository<RoomAsset>(context), IRoomAssetRepository
{
    public Task<Guid?> GetOrganizationIdAsync(Guid roomId, Guid assetId, CancellationToken cancellationToken = default) =>
        Context.RoomAssets
            .Where(a => a.Id == assetId && a.RoomId == roomId)
            .Select(a => (Guid?)a.Room!.Property!.OrganizationId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<EntityWithOrganizationId<RoomAsset>?> GetByIdWithOrganizationIdForUpdateAsync(
        Guid roomId, Guid assetId, CancellationToken cancellationToken = default) =>
        Context.RoomAssets
            .FromSql($"SELECT * FROM room_assets WHERE id = {assetId} AND room_id = {roomId} FOR UPDATE")
            .Select(a => new EntityWithOrganizationId<RoomAsset>(a, a.Room!.Property!.OrganizationId))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<EntityWithOrganizationId<RoomAsset>?> GetAggregateAsNoTrackingAsync(
        Guid roomId, Guid assetId, CancellationToken cancellationToken = default) =>
        Context.RoomAssets
            .AsNoTracking()
            .Include(a => a.ConditionHistories).ThenInclude(h => h.Media).ThenInclude(m => m.MediaAsset)
            .Where(a => a.Id == assetId && a.RoomId == roomId)
            .Select(a => new EntityWithOrganizationId<RoomAsset>(a, a.Room!.Property!.OrganizationId))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<EntityWithOrganizationId<RoomAsset>?> GetAggregateForUpdateAsync(
        Guid roomId, Guid assetId, CancellationToken cancellationToken = default)
    {
        var locked = await GetByIdWithOrganizationIdForUpdateAsync(roomId, assetId, cancellationToken);
        if (locked is not null)
        {
            await LoadConditionHistoriesAsync([assetId], cancellationToken);
        }

        return locked;
    }

    public async Task<List<RoomAsset>> ListAggregatesByRoomIdForUpdateAsync(
        Guid roomId, CancellationToken cancellationToken = default)
    {
        var assets = await Context.RoomAssets
            .FromSql($"SELECT * FROM room_assets WHERE room_id = {roomId} FOR UPDATE")
            .ToListAsync(cancellationToken);

        await LoadConditionHistoriesAsync(assets.Select(a => a.Id).ToList(), cancellationToken);

        return assets;
    }

    // After the lock, so the entries are the ones committed by whoever held it; EF attaches them to the tracked assets
    private Task LoadConditionHistoriesAsync(IReadOnlyCollection<Guid> assetIds, CancellationToken cancellationToken) =>
        Context.RoomAssetConditionHistories
            .Include(h => h.Media).ThenInclude(m => m.MediaAsset)
            .Where(h => assetIds.Contains(h.AssetId))
            .LoadAsync(cancellationToken);
}
