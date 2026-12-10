using Microsoft.EntityFrameworkCore;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Media;

namespace BoardingHouse.Infrastructure.Repositories;

public class MediaAssetRepository(AppDbContext context) : Repository<MediaAsset>(context), IMediaAssetRepository
{
    public async Task<MediaAsset?> GetByEntityAsync(
        MediaAssetEntityType entityType,
        Guid entityId,
        CancellationToken cancellationToken = default)
    {
        return await Context.MediaAssets
            .FirstOrDefaultAsync(m => m.EntityType == entityType && m.EntityId == entityId, cancellationToken);
    }
}
