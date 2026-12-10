using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;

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

    public Task<List<Lease>> ListLastBilledLeasesOfMonthByRoomIdsAsync(
        IReadOnlyCollection<Guid> roomIds, BillingMonth readingMonth, CancellationToken cancellationToken = default) =>
        context.UtilityReadings
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(r => roomIds.Contains(r.RoomId)
                && r.ReadingMonth == readingMonth
                && r.BilledLeaseId != null
                && r.DeletedAt == null)
            .GroupBy(r => r.RoomId)
            .Select(g => g
                .OrderByDescending(r => r.CreatedAt)
                .ThenBy(r => r.Id)
                .Select(r => r.BilledLease!)
                .First())
            .ToListAsync(cancellationToken);

    public Task<List<UtilityReading>> ListUninvoicedByBilledLeaseIdAsync(
        Guid leaseId, BillingMonth upToMonth, CancellationToken cancellationToken = default)
    {
        var liveUtilityItems = InvoiceItemQueries.Live(context)
            .Where(i => i.SourceType == InvoiceItemSourceType.Utility);

        return context.UtilityReadings
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(r => r.Service)
            .Where(r => r.BilledLeaseId == leaseId
                && r.ReadingMonth <= upToMonth
                && r.DeletedAt == null
                && !liveUtilityItems.Any(i => i.SourceId == r.Id))
            .OrderBy(r => r.ReadingMonth)
            .ThenBy(r => r.ServiceId)
            .ToListAsync(cancellationToken);
    }

    public Task<PagedResult<UtilityReadingWithInvoice>> SearchByBilledLeaseIdAsync(
        Guid leaseId,
        Guid? serviceId,
        BillingMonth? from,
        BillingMonth? to,
        bool? invoiced,
        PageRequest pageRequest,
        Expression<Func<UtilityReading, object>> sortField,
        SortOrder sortOrder,
        CancellationToken cancellationToken = default)
    {
        var liveUtilityItems = InvoiceItemQueries.Live(context)
            .Where(i => i.SourceType == InvoiceItemSourceType.Utility);
        var images = context.MediaAssets
            .Where(m => m.EntityType == MediaAssetEntityType.UtilityReadingImage && m.DeletedAt == null);

        var readings = context.UtilityReadings
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Include(r => r.Service)
            .Include(r => r.BilledLease)
            .Where(r => r.BilledLeaseId == leaseId && r.DeletedAt == null);

        if (serviceId is not null)
        {
            readings = readings.Where(r => r.ServiceId == serviceId);
        }

        if (from is { } fromMonth)
        {
            readings = readings.Where(r => r.ReadingMonth >= fromMonth);
        }

        if (to is { } toMonth)
        {
            readings = readings.Where(r => r.ReadingMonth <= toMonth);
        }

        if (invoiced is not null)
        {
            readings = readings.Where(r => liveUtilityItems.Any(i => i.SourceId == r.Id) == invoiced);
        }

        return readings.ToPagedResultAsync(
            pageRequest,
            sortField,
            sortOrder,
            page => page
                .LeftJoin(images, r => r.Id, m => m.EntityId, (r, m) => new { Reading = r, Media = m })
                .Select(x => new UtilityReadingWithInvoice(
                    x.Reading,
                    x.Media == null ? null : new MediaLocation(x.Media.StorageKey, x.Media.MimeType),
                    liveUtilityItems.Where(i => i.SourceId == x.Reading.Id).Select(i => (Guid?)i.InvoiceId).FirstOrDefault(),
                    liveUtilityItems.Where(i => i.SourceId == x.Reading.Id).Select(i => i.Invoice!.InvoiceNumber).FirstOrDefault())),
            cancellationToken);
    }
}
