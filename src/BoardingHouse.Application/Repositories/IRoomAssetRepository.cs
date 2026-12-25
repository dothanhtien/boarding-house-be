using BoardingHouse.Application.Common;
using BoardingHouse.Domain.Properties;

namespace BoardingHouse.Application.Repositories;

public interface IRoomAssetRepository : IRepository<RoomAsset>
{
    Task<Guid?> GetOrganizationIdAsync(Guid roomId, Guid assetId, CancellationToken cancellationToken = default);

    Task<EntityWithOrganizationId<RoomAsset>?> GetByIdWithOrganizationIdForUpdateAsync(
        Guid roomId, Guid assetId, CancellationToken cancellationToken = default);

    Task<EntityWithOrganizationId<RoomAsset>?> GetAggregateAsNoTrackingAsync(
        Guid roomId, Guid assetId, CancellationToken cancellationToken = default);

    Task<EntityWithOrganizationId<RoomAsset>?> GetAggregateForUpdateAsync(
        Guid roomId, Guid assetId, CancellationToken cancellationToken = default);

    Task<List<RoomAsset>> ListAggregatesByRoomIdForUpdateAsync(Guid roomId, CancellationToken cancellationToken = default);
}
