using BoardingHouse.Domain.Media;

namespace BoardingHouse.Application.Repositories;

public interface IMediaAssetRepository : IRepository<MediaAsset>
{
    Task<MediaAsset?> GetByEntityAsync(
        MediaAssetEntityType entityType,
        Guid entityId,
        CancellationToken cancellationToken = default);
}
