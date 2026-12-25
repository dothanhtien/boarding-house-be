using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class UtilityReadingRepository(AppDbContext context) : IUtilityReadingRepository
{
    public Task<UtilityReading?> GetByIdAsync(Guid roomId, Guid readingId, CancellationToken cancellationToken = default) =>
        context.UtilityReadings.FirstOrDefaultAsync(r => r.Id == readingId && r.RoomId == roomId, cancellationToken);

    public Task<bool> ExistsByServiceIdAsync(Guid serviceId, CancellationToken cancellationToken = default) =>
        context.UtilityReadings.AnyAsync(r => r.ServiceId == serviceId, cancellationToken);

    public Task<Guid> GetLatestIdOfMeterAsync(Guid roomId, Guid serviceId, CancellationToken cancellationToken = default) =>
        context.UtilityReadings
            .Where(r => r.RoomId == roomId && r.ServiceId == serviceId)
            .OrderByDescending(r => r.ReadOn)
            .ThenByDescending(r => r.CreatedAt)
            .Select(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public Task AddRangeAsync(IEnumerable<UtilityReading> readings, CancellationToken cancellationToken = default) =>
        context.UtilityReadings.AddRangeAsync(readings, cancellationToken);

    public void SoftDelete(UtilityReading reading) => context.UtilityReadings.Remove(reading);

    public Task<List<EntityWithMedia<UtilityReading>>> ListByRoomAndMonthWithImageAsync(Guid roomId, BillingMonth readingMonth, CancellationToken cancellationToken = default) =>
        context.UtilityReadings
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(r => r.Service)
            .Include(r => r.BilledLease)
            .Where(r => r.RoomId == roomId && r.ReadingMonth == readingMonth && r.DeletedAt == null)
            .LeftJoin(
                context.MediaAssets.Where(m => m.EntityType == MediaAssetEntityType.UtilityReadingImage && m.DeletedAt == null),
                r => r.Id,
                m => m.EntityId,
                (r, m) => new EntityWithMedia<UtilityReading>(r, m == null ? null : new MediaLocation(m.StorageKey, m.MimeType)))
            .ToListAsync(cancellationToken);

    public Task<List<UtilityReading>> ListLatestByRoomIdAsync(Guid roomId, CancellationToken cancellationToken = default) =>
        context.UtilityReadings
            .AsNoTracking()
            .Where(r => r.RoomId == roomId)
            .GroupBy(r => r.ServiceId)
            .Select(g => g.OrderByDescending(r => r.ReadOn).ThenByDescending(r => r.CreatedAt).First())
            .ToListAsync(cancellationToken);

    public Task<List<UtilityReading>> ListUninvoicedByBilledLeaseIdAsync(
        Guid leaseId, BillingMonth upToMonth, CancellationToken cancellationToken = default)
    {
        var liveUtilityItems = InvoiceItemQueries.Live(context)
            .Where(i => i.SourceType == InvoiceItemSourceType.Utility);

        var uninvoiced = context.UtilityReadings
            .IgnoreQueryFilters()
            .Where(r => r.BilledLeaseId == leaseId
                && r.DeletedAt == null
                && !liveUtilityItems.Any(i => i.SourceId == r.Id));

        // A move-out reading is the lease's last on its meter: it waits until the periodic readings before it are
        // billed, so a meter's consumption is never invoiced out of order
        return uninvoiced
            .AsNoTracking()
            .Include(r => r.Service)
            .Where(r => r.ReadingMonth <= upToMonth
                || (r.Type == UtilityReadingType.MoveOut
                    && !uninvoiced.Any(p => p.ServiceId == r.ServiceId
                        && p.Type == UtilityReadingType.Periodic
                        && p.ReadingMonth > upToMonth)))
            .OrderBy(r => r.ReadOn)
            .ThenBy(r => r.CreatedAt)
            .ThenBy(r => r.ServiceId)
            .ToListAsync(cancellationToken);
    }

    public async Task<Dictionary<Guid, BillingMonth>> ListLatestPeriodicMonthsAsync(
        Guid roomId, CancellationToken cancellationToken = default) =>
        (await context.UtilityReadings
            .AsNoTracking()
            .Where(r => r.RoomId == roomId && r.Type == UtilityReadingType.Periodic)
            .GroupBy(r => r.ServiceId)
            .Select(g => g.OrderByDescending(r => r.ReadOn).ThenByDescending(r => r.CreatedAt).First())
            .ToListAsync(cancellationToken))
        .ToDictionary(r => r.ServiceId, r => r.ReadingMonth!.Value);

    public async Task<HashSet<(Guid ServiceId, Guid LeaseId)>> ListMoveOutsAsync(
        Guid roomId, CancellationToken cancellationToken = default) =>
        (await context.UtilityReadings
            .Where(r => r.RoomId == roomId && r.Type == UtilityReadingType.MoveOut)
            .Select(r => new { r.ServiceId, LeaseId = r.BilledLeaseId!.Value })
            .ToListAsync(cancellationToken))
        .Select(r => (r.ServiceId, r.LeaseId))
        .ToHashSet();
}
