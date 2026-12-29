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

    private sealed record MonthReading(ReadingRow Row, UtilityService Service);

    private sealed class MeterChains(
        Dictionary<(Guid RoomId, Guid ServiceId), UtilityReading> latest,
        IReadOnlyDictionary<Guid, Lease> activeLeases,
        ILookup<Guid, Lease> closedLeases,
        HashSet<(Guid RoomId, Guid ServiceId, Guid LeaseId)> movedOut)
    {
        public UtilityReading? LatestOf(Guid roomId, Guid serviceId) => latest.GetValueOrDefault((roomId, serviceId));

        public IEnumerable<Lease> ClosedLeasesOf(Guid roomId) => closedLeases[roomId];

        public MeterChain Of(Guid roomId, Guid serviceId) => new(
            LatestOf(roomId, serviceId),
            activeLeases.GetValueOrDefault(roomId),
            closedLeases[roomId].ToList(),
            movedOut.Where(m => m.RoomId == roomId && m.ServiceId == serviceId).Select(m => m.LeaseId).ToHashSet());
    }

    private static readonly Dictionary<string, Expression<Func<ReadingRoomRow, object>>> ReadingRoomSortableFields =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [""] = r => r.Room.RoomNumber,
            ["roomNumber"] = r => r.Room.RoomNumber
        };

    private static readonly Dictionary<string, Expression<Func<UtilityReading, object>>> LeaseReadingSortableFields =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [""] = r => r.ReadOn,
            ["readingMonth"] = r => r.ReadingMonth!,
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

        var meters = MeterQueries.Of(context, rooms);
        var monthReadings = context.UtilityReadings
            .Where(u => u.ReadingMonth == readingMonth && u.Room!.PropertyId == propertyId);

        var counted = rooms.Select(r => new ReadingRoomRow
        {
            Room = r,
            MeterCount = meters.Count(m => m.RoomId == r.Id)
                + monthReadings.Count(u => u.RoomId == r.Id
                    && !meters.Any(m => m.RoomId == r.Id && m.Service.Id == u.ServiceId)),
            RecordedCount = monthReadings.Count(u => u.RoomId == r.Id)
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
        var pendingMoveOuts = await ListPendingMoveOutsAsync(roomIds, readingMonth, activeLeases, cancellationToken);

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
                    PendingMoveOutLease = ToLeaseResponse(pendingMoveOuts.GetValueOrDefault(r.Room.Id)),
                    MeterCount = r.MeterCount,
                    RecordedCount = r.RecordedCount,
                    Status = r.MeterCount == 0 ? UtilityReadingRoomStatus.NoMeters
                        : r.RecordedCount == r.MeterCount ? UtilityReadingRoomStatus.Recorded
                        : pendingMoveOuts.ContainsKey(r.Room.Id) ? UtilityReadingRoomStatus.Blocked
                        : r.RecordedCount == 0 ? UtilityReadingRoomStatus.Pending
                        : UtilityReadingRoomStatus.Partial
                })
                .ToList(),
            Page = paged.Page,
            PageSize = paged.PageSize,
            TotalItems = paged.TotalItems
        };
    }

    public async Task<UtilityReadingRoomMetersResponse?> GetRoomMetersAsync(
        Guid roomId, BillingMonth? readingMonth, CancellationToken cancellationToken = default)
    {
        var room = await context.Rooms.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roomId, cancellationToken);
        if (room is null)
        {
            return null;
        }

        var readOn = PreviewReadOn(readingMonth);
        var services = await MeterQueries.Of(context, context.Rooms.Where(r => r.Id == roomId))
            .Select(m => m.Service)
            .AsNoTracking()
            .OrderBy(s => s.Name)
            .ToListAsync(cancellationToken);
        var activeLease = await ActiveLeasesOf(readingMonth).FirstOrDefaultAsync(l => l.RoomId == roomId, cancellationToken);
        var activeLeases = activeLease is null
            ? new Dictionary<Guid, Lease>()
            : new Dictionary<Guid, Lease> { [roomId] = activeLease };
        var chains = await LoadMeterChainsAsync([roomId], activeLeases, readOn, cancellationToken);

        var monthReadings = readingMonth is { } month
            ? await ListMonthReadingsAsync(roomId, month, cancellationToken)
            : new Dictionary<Guid, MonthReading>();
        var resolutions = services
            .Where(s => !monthReadings.ContainsKey(s.Id))
            .ToDictionary(
                s => s.Id,
                s => chains.Of(roomId, s.Id).Resolve(UtilityReadingType.Periodic, readOn, moveOutLeaseId: null));

        var lease = readingMonth is { } shownMonth
            ? (await ListLastBilledLeasesAsync([roomId], shownMonth, cancellationToken)).GetValueOrDefault(roomId) ?? activeLease
            : activeLease ?? chains.ClosedLeasesOf(roomId).FirstOrDefault(l => resolutions.Values.Any(r => r.BilledLeaseId == l.Id));
        var pendingMoveOutLease = services
            .Select(s => resolutions.GetValueOrDefault(s.Id)?.PendingMoveOutLease)
            .FirstOrDefault(l => l is not null);

        var leaseIds = monthReadings.Values
            .Select(r => r.Row.Reading.BilledLeaseId)
            .Concat(resolutions.Values.Select(r => r.BilledLeaseId))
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

        // Must charge the same period and tenants as InvoiceCalculator: change them together
        var chargedLease = lease is null || readingMonth is null
            ? null
            : await context.Leases
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Include(l => l.Tenants.Where(t => t.DeletedAt == null))
                .FirstAsync(l => l.Id == lease.Id, cancellationToken);
        var chargedPeriod = readingMonth is { } chargedMonth ? chargedLease?.GetOccupiedPeriod(chargedMonth) : null;
        var tenantCount = chargedPeriod is { } period ? chargedLease!.CountTenantsIn(period) : 0;

        var meteredIds = services.Select(s => s.Id).ToHashSet();
        var meterServices = services
            .Concat(monthReadings.Values.Select(r => r.Service).Where(s => !meteredIds.Contains(s.Id)))
            .OrderBy(s => s.Name)
            .ToList();
        var meterIds = meterServices.Select(s => s.Id).ToHashSet();

        return new UtilityReadingRoomMetersResponse
        {
            RoomId = room.Id,
            RoomNumber = room.RoomNumber,
            RoomStatus = room.RoomStatus,
            ReadingMonth = readingMonth?.FirstDay,
            Lease = ToLeaseResponse(lease),
            PendingMoveOutLease = ToLeaseResponse(pendingMoveOutLease),
            Meters = meterServices
                .Select(service =>
                {
                    var reading = monthReadings.GetValueOrDefault(service.Id)?.Row;
                    var resolution = resolutions.GetValueOrDefault(service.Id);
                    var billedLeaseId = reading is null ? resolution?.BilledLeaseId : reading.Reading.BilledLeaseId;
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
                        Latest = ToSummary(chains.LatestOf(roomId, service.Id)),
                        Reading = reading is null ? null : WithImageUrl(reading),
                        BilledLeaseId = billedLeaseId,
                        PendingMoveOutLeaseId = resolution?.PendingMoveOutLease?.Id,
                        EffectiveUnitPrice = leaseService?.EffectiveUnitPrice(leaseService.Service!)
                    };
                })
                .ToList(),
            OtherCharges = chargedPeriod is null
                ? []
                : leaseServices.Values
                    .Where(s => s.LeaseId == chargedLease!.Id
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
            readings = readings.Where(r => r.Type == UtilityReadingType.Periodic ? r.ReadingMonth >= fromMonth : r.ReadOn >= from);
        }

        if (query.To is { } to)
        {
            var toMonth = BillingMonth.FromFirstDay(to);
            var lastDay = toMonth.LastDay;
            readings = readings.Where(r => r.Type == UtilityReadingType.Periodic ? r.ReadingMonth <= toMonth : r.ReadOn <= lastDay);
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

    private IQueryable<Lease> ActiveLeasesOf(BillingMonth? month) =>
        month is { } periodicMonth
            ? ActiveLeasesOfMonth(periodicMonth)
            : context.Leases.AsNoTracking().Where(l => l.Status == LeaseStatus.Active);

    private async Task<Dictionary<Guid, MonthReading>> ListMonthReadingsAsync(
        Guid roomId, BillingMonth month, CancellationToken cancellationToken) =>
        (await Readings()
            .Where(r => r.RoomId == roomId && r.ReadingMonth == month)
            .LeftJoin(Images(), r => r.Id, m => m.EntityId, (r, m) => new { Reading = r, Image = m })
            .Select(x => new MonthReading(
                new ReadingRow(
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
                x.Reading.Service))
            .ToListAsync(cancellationToken))
        .ToDictionary(x => x.Row.Reading.ServiceId);

    private async Task<MeterChains> LoadMeterChainsAsync(
        IReadOnlyCollection<Guid> roomIds,
        IReadOnlyDictionary<Guid, Lease> activeLeases,
        DateOnly readOn,
        CancellationToken cancellationToken)
    {
        var latest = (await Readings()
                .Where(r => roomIds.Contains(r.RoomId))
                .GroupBy(r => new { r.RoomId, r.ServiceId })
                .Select(g => g.OrderByDescending(r => r.ReadOn).ThenByDescending(r => r.CreatedAt).First())
                .ToListAsync(cancellationToken))
            .ToDictionary(r => (r.RoomId, r.ServiceId));

        var closedLeases = await ClosedLeaseQueries.Since(context, MeterChain.ClosedLeasesSince(latest.Values, readOn))
            .Where(l => roomIds.Contains(l.RoomId))
            .ToListAsync(cancellationToken);
        var closedLeaseIds = closedLeases.Select(l => (Guid?)l.Id).ToList();

        var movedOut = (await Readings()
                .Where(r => r.Type == UtilityReadingType.MoveOut && closedLeaseIds.Contains(r.BilledLeaseId))
                .Select(r => new { r.RoomId, r.ServiceId, LeaseId = r.BilledLeaseId!.Value })
                .ToListAsync(cancellationToken))
            .Select(r => (r.RoomId, r.ServiceId, r.LeaseId))
            .ToHashSet();

        return new MeterChains(latest, activeLeases, closedLeases.ToLookup(l => l.RoomId), movedOut);
    }

    private async Task<Dictionary<Guid, Lease>> ListPendingMoveOutsAsync(
        List<Guid> roomIds,
        BillingMonth readingMonth,
        IReadOnlyDictionary<Guid, Lease> activeLeases,
        CancellationToken cancellationToken)
    {
        var readOn = PreviewReadOn(readingMonth);
        var recorded = (await Readings()
                .Where(r => roomIds.Contains(r.RoomId) && r.ReadingMonth == readingMonth)
                .Select(r => new { r.RoomId, r.ServiceId })
                .ToListAsync(cancellationToken))
            .Select(r => (r.RoomId, r.ServiceId))
            .ToHashSet();
        var unrecordedMeters = (await MeterQueries.Of(context, context.Rooms.Where(r => roomIds.Contains(r.Id)))
                .OrderBy(m => m.Service.Name)
                .Select(m => new { m.RoomId, ServiceId = m.Service.Id })
                .ToListAsync(cancellationToken))
            .Where(m => !recorded.Contains((m.RoomId, m.ServiceId)))
            .ToList();
        var chains = await LoadMeterChainsAsync(roomIds, activeLeases, readOn, cancellationToken);

        return unrecordedMeters
            .Select(m => (m.RoomId, chains.Of(m.RoomId, m.ServiceId)
                .Resolve(UtilityReadingType.Periodic, readOn, moveOutLeaseId: null)
                .PendingMoveOutLease))
            .Where(m => m.PendingMoveOutLease is not null)
            .GroupBy(m => m.RoomId)
            .ToDictionary(g => g.Key, g => g.First().PendingMoveOutLease!);
    }

    private static DateOnly PreviewReadOn(BillingMonth? readingMonth)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return readingMonth is { } month && month.LastDay < today ? month.LastDay : today;
    }

    private static UtilityReadingSummaryResponse? ToSummary(UtilityReading? reading) =>
        reading is null
            ? null
            : new UtilityReadingSummaryResponse
            {
                Id = reading.Id,
                Type = reading.Type,
                ReadOn = reading.ReadOn,
                ReadingMonth = reading.ReadingMonth?.FirstDay,
                CurrentValue = reading.CurrentValue
            };
}
