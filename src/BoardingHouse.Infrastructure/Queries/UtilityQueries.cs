using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.UtilityReadings;
using BoardingHouse.Application.DTOs.UtilityServices;
using BoardingHouse.Application.Mappings;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;

namespace BoardingHouse.Infrastructure.Queries;

public class UtilityQueries(AppDbContext context, IStorageProvider storageProvider) : IUtilityQueries
{
    // Not a positional record: EF cannot translate the Where / OrderBy below on constructor arguments
    private sealed class ReadingRoomRow
    {
        public required Room Room { get; init; }
        public required int MeterCount { get; init; }
        public required int RecordedCount { get; init; }
    }

    private sealed record ReadingRow(UtilityReadingResponse Reading, string? ImageStorageKey, string? ImageMimeType);

    private static readonly Dictionary<string, Expression<Func<ReadingRoomRow, object>>> ReadingRoomSortableFields =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [""] = r => r.Room.RoomNumber,
            ["roomNumber"] = r => r.Room.RoomNumber
        };

    private static readonly Dictionary<string, Expression<Func<UtilityReading, object>>> LeaseReadingSortableFields =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [""] = r => r.ReadingMonth,
            ["readingMonth"] = r => r.ReadingMonth,
            ["readOn"] = r => r.ReadOn
        };

    public Task<List<UtilityServiceResponse>> ListServicesAsync(
        UtilityServiceListQuery query, CancellationToken cancellationToken = default)
    {
        var services = context.UtilityServices.Where(s => s.PropertyId == query.PropertyId);

        if (query.Type is not null)
        {
            services = services.Where(s => s.Type == query.Type);
        }

        if (query.IsActive is not null)
        {
            services = services.Where(s => s.IsActive == query.IsActive);
        }

        return services.OrderBy(s => s.Name).Select(UtilityServiceResponseMappings.Projection).ToListAsync(cancellationToken);
    }

    public Task<UtilityServiceResponse?> GetServiceAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.UtilityServices
            .Where(s => s.Id == id)
            .Select(UtilityServiceResponseMappings.Projection)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<PagedResult<UtilityReadingRoomListItemResponse>> SearchReadingRoomsAsync(
        Guid propertyId, UtilityReadingRoomListQuery query, CancellationToken cancellationToken = default)
    {
        var readingMonth = BillingMonth.FromFirstDay(query.ReadingMonth!.Value);
        var rooms = context.Rooms.Where(r => r.PropertyId == propertyId);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = LikePattern.Contains(query.Search.Trim());
            rooms = rooms.Where(r => EF.Functions.ILike(r.RoomNumber, pattern, LikePattern.EscapeCharacter));
        }

        var meteredServices = MeteredServices(propertyId);
        var meterCount = await meteredServices.CountAsync(cancellationToken);

        var recordedCounts = context.UtilityReadings
            .Where(u => u.ReadingMonth == readingMonth && u.Room!.PropertyId == propertyId)
            .LeftJoin(meteredServices, u => u.ServiceId, s => s.Id, (u, s) => new { u.RoomId, IsMetered = s != null })
            .GroupBy(u => u.RoomId)
            .Select(g => new
            {
                RoomId = g.Key,
                Count = g.Count(),
                MeteredCount = g.Count(u => u.IsMetered)
            });

        // A reading on a service that is no longer metered still counts as a meter of the room for that month
        var counted = rooms.LeftJoin(
            recordedCounts,
            r => r.Id,
            c => c.RoomId,
            (r, c) => new ReadingRoomRow
            {
                Room = r,
                MeterCount = meterCount + ((int?)c!.Count ?? 0) - ((int?)c.MeteredCount ?? 0),
                RecordedCount = (int?)c.Count ?? 0
            });

        if (query.Recorded is bool isRecorded)
        {
            counted = counted.Where(r => (r.RecordedCount == r.MeterCount) == isRecorded);
        }

        var sortField = ReadingRoomSortableFields.GetValueOrDefault(query.SortBy ?? "", ReadingRoomSortableFields[""]);
        var paged = await counted.ToPagedResultAsync(
            query, sortField, query.SortOrder, x => x.Room.Id, page => page, cancellationToken);

        var roomIds = paged.Items.Select(r => r.Room.Id).ToList();
        var activeLeases = (await ActiveLeasesOfMonth(readingMonth)
                .Where(l => roomIds.Contains(l.RoomId))
                .ToListAsync(cancellationToken))
            .ToDictionary(l => l.RoomId);
        var lastBilledLeases = await ListLastBilledLeasesAsync(roomIds, readingMonth, cancellationToken);

        return new PagedResult<UtilityReadingRoomListItemResponse>
        {
            Items = paged.Items
                .Select(r => new UtilityReadingRoomListItemResponse
                {
                    RoomId = r.Room.Id,
                    RoomNumber = r.Room.RoomNumber,
                    RoomStatus = r.Room.RoomStatus,
                    Lease = ToLeaseResponse(
                        lastBilledLeases.GetValueOrDefault(r.Room.Id) ?? activeLeases.GetValueOrDefault(r.Room.Id)),
                    MeterCount = r.MeterCount,
                    RecordedCount = r.RecordedCount,
                    Status = r.MeterCount == 0 ? UtilityReadingRoomStatus.NoMeters
                        : r.RecordedCount == r.MeterCount ? UtilityReadingRoomStatus.Recorded
                        : r.RecordedCount == 0 ? UtilityReadingRoomStatus.Pending
                        : UtilityReadingRoomStatus.Partial
                })
                .ToList(),
            Page = paged.Page,
            PageSize = paged.PageSize,
            TotalItems = paged.TotalItems
        };
    }

    // Loaded as entities: which charges apply and how much they are is LeaseUtilityService's rule (IsBillable, EffectiveUnitPrice, ChargeFor), not rewritten here
    public async Task<UtilityReadingRoomMetersResponse?> GetRoomMetersAsync(
        Guid roomId, BillingMonth readingMonth, CancellationToken cancellationToken = default)
    {
        var room = await context.Rooms.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roomId, cancellationToken);
        if (room is null)
        {
            return null;
        }

        var services = await MeteredServices(room.PropertyId).AsNoTracking().OrderBy(s => s.Name).ToListAsync(cancellationToken);
        var latestByService = await context.UtilityReadings
            .Where(r => r.RoomId == roomId)
            .GroupBy(r => r.ServiceId)
            .Select(g => g
                .OrderByDescending(r => r.ReadOn)
                .ThenByDescending(r => r.CreatedAt)
                .Select(r => new
                {
                    r.ServiceId,
                    Summary = new UtilityReadingSummaryResponse
                    {
                        Id = r.Id,
                        Type = r.Type,
                        ReadOn = r.ReadOn,
                        ReadingMonth = r.ReadingMonth == null ? null : r.ReadingMonth.Value.FirstDay,
                        CurrentValue = r.CurrentValue
                    }
                })
                .First())
            .ToDictionaryAsync(x => x.ServiceId, x => x.Summary, cancellationToken);
        var activeLease = await ActiveLeasesOfMonth(readingMonth).FirstOrDefaultAsync(l => l.RoomId == roomId, cancellationToken);

        var monthReadings = (await Readings()
                .Where(r => r.RoomId == roomId && r.ReadingMonth == readingMonth)
                .LeftJoin(Images(), r => r.Id, m => m.EntityId, (r, m) => new { Reading = r, Image = m })
                .Select(x => new
                {
                    Row = new ReadingRow(
                        new UtilityReadingResponse
                        {
                            Id = x.Reading.Id,
                            RoomId = x.Reading.RoomId,
                            ServiceId = x.Reading.ServiceId,
                            ServiceName = x.Reading.Service!.Name,
                            Unit = x.Reading.Service.Unit,
                            ReadOn = x.Reading.ReadOn,
                            Type = x.Reading.Type,
                            ReadingMonth = x.Reading.ReadingMonth == null ? null : x.Reading.ReadingMonth.Value.FirstDay,
                            BilledLeaseId = x.Reading.BilledLeaseId,
                            BilledLeaseCode = x.Reading.BilledLease == null ? null : x.Reading.BilledLease.LeaseCode,
                            PreviousValue = x.Reading.PreviousValue,
                            CurrentValue = x.Reading.CurrentValue,
                            Consumption = x.Reading.Consumption,
                            CreatedAt = x.Reading.CreatedAt,
                            CreatedBy = x.Reading.CreatedBy
                        },
                        x.Image == null ? null : x.Image.StorageKey,
                        x.Image == null ? null : x.Image.MimeType),
                    x.Reading.Service
                })
                .ToListAsync(cancellationToken))
            .ToDictionary(x => x.Row.Reading.ServiceId);
        var lease = (await ListLastBilledLeasesAsync([roomId], readingMonth, cancellationToken)).GetValueOrDefault(roomId)
            ?? activeLease;

        var leaseIds = monthReadings.Values
            .Select(r => r.Row.Reading.BilledLeaseId)
            .Append(activeLease?.Id)
            .Append(lease?.Id)
            .OfType<Guid>()
            .Distinct()
            .ToList();
        var leaseServices = (await context.LeaseUtilityServices
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Include(s => s.Service)
                .Where(s => leaseIds.Contains(s.LeaseId))
                .ToListAsync(cancellationToken))
            .ToDictionary(s => (s.LeaseId, s.ServiceId));

        var tenantCount = lease is null
            ? 0
            : await context.LeaseTenants.CountAsync(
                t => t.LeaseId == lease.Id
                    && (t.JoinedDate ?? t.Lease!.StartDate) <= readingMonth.LastDay
                    && (t.LeftDate == null || t.LeftDate >= readingMonth.FirstDay),
                cancellationToken);

        var meteredIds = services.Select(s => s.Id).ToHashSet();
        var meterServices = services
            .Concat(monthReadings.Values.Select(r => r.Service!).Where(s => !meteredIds.Contains(s.Id)))
            .OrderBy(s => s.Name)
            .ToList();
        var meterIds = meterServices.Select(s => s.Id).ToHashSet();

        return new UtilityReadingRoomMetersResponse
        {
            RoomId = room.Id,
            RoomNumber = room.RoomNumber,
            RoomStatus = room.RoomStatus,
            ReadingMonth = readingMonth.FirstDay,
            Lease = ToLeaseResponse(lease),
            Meters = meterServices
                .Select(service =>
                {
                    var reading = monthReadings.GetValueOrDefault(service.Id)?.Row;
                    var billedLeaseId = reading is null ? activeLease?.Id : reading.Reading.BilledLeaseId;
                    var leaseService = billedLeaseId is null
                        ? null
                        : leaseServices.GetValueOrDefault((billedLeaseId.Value, service.Id));
                    if (reading is null && leaseService is not null && !leaseService.IsBillable(leaseService.Service!))
                    {
                        leaseService = null;
                    }

                    return new UtilityReadingRoomMeterResponse
                    {
                        ServiceId = service.Id,
                        ServiceName = service.Name,
                        Unit = service.Unit,
                        Latest = latestByService.GetValueOrDefault(service.Id),
                        Reading = reading is null ? null : WithImageUrl(reading),
                        BilledLeaseId = billedLeaseId,
                        EffectiveUnitPrice = leaseService?.EffectiveUnitPrice(leaseService.Service!)
                    };
                })
                .ToList(),
            OtherCharges = lease is null
                ? []
                : leaseServices.Values
                    .Where(s => s.LeaseId == lease.Id
                        && s.IsBillable(s.Service!)
                        && s.Service!.BillingMethod != UtilityBillingMethod.Metered
                        && !meterIds.Contains(s.ServiceId))
                    .OrderBy(s => s.Service!.Name)
                    .Select(s => new UtilityReadingRoomChargeResponse
                    {
                        ServiceId = s.ServiceId,
                        ServiceName = s.Service!.Name,
                        BillingMethod = s.Service.BillingMethod,
                        Unit = s.Service.Unit,
                        UnitPrice = s.EffectiveUnitPrice(s.Service),
                        Quantity = s.BillableQuantity(s.Service, tenantCount),
                        Amount = s.ChargeFor(s.Service, tenantCount)
                    })
                    .ToList()
        };
    }

    public async Task<PagedResult<UtilityReadingResponse>> SearchReadingsByLeaseAsync(
        Guid leaseId, LeaseUtilityReadingListQuery query, CancellationToken cancellationToken = default)
    {
        var liveUtilityItems = LiveUtilityItems();
        var readings = Readings().Where(r => r.BilledLeaseId == leaseId);

        if (query.ServiceId is not null)
        {
            readings = readings.Where(r => r.ServiceId == query.ServiceId);
        }

        if (query.From is { } from)
        {
            var fromMonth = BillingMonth.FromFirstDay(from);
            readings = readings.Where(r => r.ReadingMonth >= fromMonth);
        }

        if (query.To is { } to)
        {
            var toMonth = BillingMonth.FromFirstDay(to);
            readings = readings.Where(r => r.ReadingMonth <= toMonth);
        }

        if (query.Invoiced is not null)
        {
            readings = readings.Where(r => liveUtilityItems.Any(i => i.SourceId == r.Id) == query.Invoiced);
        }

        var sortField = LeaseReadingSortableFields.GetValueOrDefault(query.SortBy ?? "", LeaseReadingSortableFields[""]);
        var paged = await readings.ToPagedResultAsync(
            query,
            sortField,
            query.SortOrder,
            page => page
                .LeftJoin(Images(), r => r.Id, m => m.EntityId, (r, m) => new { Reading = r, Image = m })
                .Select(x => new ReadingRow(
                    new UtilityReadingResponse
                    {
                        Id = x.Reading.Id,
                        RoomId = x.Reading.RoomId,
                        ServiceId = x.Reading.ServiceId,
                        ServiceName = x.Reading.Service!.Name,
                        Unit = x.Reading.Service.Unit,
                        ReadOn = x.Reading.ReadOn,
                        Type = x.Reading.Type,
                        ReadingMonth = x.Reading.ReadingMonth == null ? null : x.Reading.ReadingMonth.Value.FirstDay,
                        BilledLeaseId = x.Reading.BilledLeaseId,
                        BilledLeaseCode = x.Reading.BilledLease == null ? null : x.Reading.BilledLease.LeaseCode,
                        PreviousValue = x.Reading.PreviousValue,
                        CurrentValue = x.Reading.CurrentValue,
                        Consumption = x.Reading.Consumption,
                        CreatedAt = x.Reading.CreatedAt,
                        CreatedBy = x.Reading.CreatedBy,
                        InvoiceId = liveUtilityItems.Where(i => i.SourceId == x.Reading.Id).Select(i => (Guid?)i.InvoiceId).FirstOrDefault(),
                        InvoiceNumber = liveUtilityItems.Where(i => i.SourceId == x.Reading.Id).Select(i => i.Invoice!.InvoiceNumber).FirstOrDefault()
                    },
                    x.Image == null ? null : x.Image.StorageKey,
                    x.Image == null ? null : x.Image.MimeType)),
            cancellationToken);

        return new PagedResult<UtilityReadingResponse>
        {
            Items = paged.Items.Select(WithImageUrl).ToList(),
            Page = paged.Page,
            PageSize = paged.PageSize,
            TotalItems = paged.TotalItems
        };
    }

    // A soft-deleted service or lease still shows on the readings recorded for it
    private IQueryable<UtilityReading> Readings() =>
        context.UtilityReadings.AsNoTracking().IgnoreQueryFilters().Where(r => r.DeletedAt == null);

    private IQueryable<MediaAsset> Images() =>
        context.MediaAssets.Where(m => m.EntityType == MediaAssetEntityType.UtilityReadingImage && m.DeletedAt == null);

    private IQueryable<InvoiceItem> LiveUtilityItems() =>
        InvoiceItemQueries.Live(context).Where(i => i.SourceType == InvoiceItemSourceType.Utility);

    private IQueryable<UtilityService> MeteredServices(Guid propertyId) =>
        context.UtilityServices.Where(s => s.PropertyId == propertyId
            && s.IsActive
            && s.BillingMethod == UtilityBillingMethod.Metered);

    private IQueryable<Lease> ActiveLeasesOfMonth(BillingMonth month) =>
        context.Leases
            .AsNoTracking()
            .Where(l => l.Status == LeaseStatus.Active
                && l.StartDate <= month.LastDay
                && (l.EndDate == null || l.EndDate >= month.FirstDay));

    private async Task<Dictionary<Guid, Lease>> ListLastBilledLeasesAsync(
        IReadOnlyCollection<Guid> roomIds, BillingMonth readingMonth, CancellationToken cancellationToken) =>
        (await Readings()
            .Where(r => roomIds.Contains(r.RoomId) && r.ReadingMonth == readingMonth && r.BilledLeaseId != null)
            .GroupBy(r => r.RoomId)
            .Select(g => g
                .OrderByDescending(r => r.CreatedAt)
                .ThenBy(r => r.Id)
                .Select(r => r.BilledLease!)
                .First())
            .ToListAsync(cancellationToken))
        .ToDictionary(l => l.RoomId);

    private static UtilityReadingRoomLeaseResponse? ToLeaseResponse(Lease? lease) =>
        lease is null ? null : new UtilityReadingRoomLeaseResponse { LeaseId = lease.Id, LeaseCode = lease.LeaseCode, Status = lease.Status };

    private UtilityReadingResponse WithImageUrl(ReadingRow row) =>
        row.ImageStorageKey is null
            ? row.Reading
            : row.Reading with { ImageUrl = storageProvider.GetUrl(row.ImageStorageKey, row.ImageMimeType!) };
}
