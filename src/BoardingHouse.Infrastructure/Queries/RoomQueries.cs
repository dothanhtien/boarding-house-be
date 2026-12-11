using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.RoomAssetConditionHistories;
using BoardingHouse.Application.DTOs.Rooms;
using BoardingHouse.Application.Mappings;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;

namespace BoardingHouse.Infrastructure.Queries;

public class RoomQueries(AppDbContext context, IStorageProvider storageProvider) : IRoomQueries
{
    private static readonly Dictionary<string, Expression<Func<Room, object>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = r => r.RoomNumber,
        ["roomNumber"] = r => r.RoomNumber,
        ["createdAt"] = r => r.CreatedAt,
        ["roomStatus"] = r => r.RoomStatus
    };

    private sealed record RoomRow(RoomResponse Room, string? CoverStorageKey, string? CoverMimeType);

    private Expression<Func<Room, RoomRow>> ToRoomRow => r => new RoomRow(
        new RoomResponse
        {
            Id = r.Id,
            PropertyId = r.PropertyId,
            RoomNumber = r.RoomNumber,
            RoomCategory = r.RoomCategory,
            RoomStatus = r.RoomStatus,
            FloorNumber = r.FloorNumber,
            Area = r.Area,
            Capacity = r.Capacity,
            MonthlyRent = r.MonthlyRent,
            DepositAmount = r.DepositAmount,
            Note = r.Note,
            CreatedAt = r.CreatedAt,
            UpdatedAt = r.UpdatedAt,
            Amenities = r.Amenities
                .OrderBy(a => a.Name)
                .ThenBy(a => a.CreatedAt)
                .ThenBy(a => a.Id)
                .Select(a => new RoomAmenityResponse { Id = a.Id, Name = a.Name, Quantity = a.Quantity, Icon = a.Icon })
                .ToList()
        },
        context.RoomMedia.Where(m => m.RoomId == r.Id && m.IsCover).Select(m => m.MediaAsset!.StorageKey).FirstOrDefault(),
        context.RoomMedia.Where(m => m.RoomId == r.Id && m.IsCover).Select(m => m.MediaAsset!.MimeType).FirstOrDefault());

    public async Task<PagedResult<RoomResponse>> SearchAsync(
        RoomListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default)
    {
        var rooms = context.Rooms.AsQueryable();

        if (organizationId is not null)
        {
            rooms = rooms.Where(r => r.Property!.OrganizationId == organizationId);
        }
        else if (allowedOrganizationIds is not null)
        {
            rooms = rooms.Where(r => allowedOrganizationIds.Contains(r.Property!.OrganizationId));
        }

        if (query.PropertyId is not null)
        {
            rooms = rooms.Where(r => r.PropertyId == query.PropertyId);
        }

        if (query.RoomCategory is not null)
        {
            rooms = rooms.Where(r => r.RoomCategory == query.RoomCategory);
        }

        if (query.RoomStatus is not null)
        {
            rooms = rooms.Where(r => r.RoomStatus == query.RoomStatus);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = LikePattern.Contains(query.Search.Trim());
            rooms = rooms.Where(r => EF.Functions.ILike(r.RoomNumber, pattern, LikePattern.EscapeCharacter));
        }

        var sortField = SortableFields.GetValueOrDefault(query.SortBy ?? "", SortableFields[""]);
        var paged = await rooms.ToPagedResultAsync(
            query, sortField, query.SortOrder, page => page.Select(ToRoomRow), cancellationToken);

        return new PagedResult<RoomResponse>
        {
            Items = paged.Items.Select(row => row.Room with { CoverUrl = CoverUrl(row) }).ToList(),
            Page = paged.Page,
            PageSize = paged.PageSize,
            TotalItems = paged.TotalItems
        };
    }

    public async Task<RoomDetailsResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var row = await context.Rooms.Where(r => r.Id == id).Select(ToRoomRow).FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var assets = await context.RoomAssets
            .AsNoTracking()
            .Where(a => a.RoomId == id)
            .OrderBy(a => a.Name)
            .ThenBy(a => a.CreatedAt)
            .ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);
        var currentPhotos = await ListCurrentPhotosAsync(assets.Select(a => a.Id).ToList(), cancellationToken);

        return new RoomDetailsResponse(row.Room with { CoverUrl = CoverUrl(row) })
        {
            Media = await ListMediaAsync(id, cancellationToken),
            Assets = assets
                .Select(a => a.ToDetailsResponse(currentPhotos.GetValueOrDefault(a.Id)))
                .ToList()
        };
    }

    private async Task<List<RoomMediaResponse>> ListMediaAsync(Guid roomId, CancellationToken cancellationToken)
    {
        var media = await context.RoomMedia
            .AsNoTracking()
            .Include(m => m.MediaAsset)
            .Where(m => m.RoomId == roomId)
            .ToListAsync(cancellationToken);

        return media.ToMediaResponses(storageProvider);
    }

    public async Task<List<RoomAssetConditionHistoryResponse>> ListConditionHistoriesAsync(
        Guid assetId, CancellationToken cancellationToken = default)
    {
        var histories = await context.RoomAssetConditionHistories
            .AsNoTracking()
            .Include(h => h.Media).ThenInclude(m => m.MediaAsset)
            .Where(h => h.AssetId == assetId)
            .OrderByDescending(h => h.ChangedAt)
            .ThenByDescending(h => h.Id)
            .ToListAsync(cancellationToken);

        return histories.Select(h => h.ToResponse(storageProvider)).ToList();
    }

    // Per asset, the latest condition entry that has photos; IsLatest tells whether a newer entry without photos exists.
    // Loaded as entities: the photo URLs come from IStorageProvider
    private async Task<Dictionary<Guid, RoomAssetCurrentPhotosResponse>> ListCurrentPhotosAsync(
        IReadOnlyCollection<Guid> assetIds, CancellationToken cancellationToken)
    {
        if (assetIds.Count == 0)
        {
            return [];
        }

        var all = context.RoomAssetConditionHistories;
        var withPhotos = all.Where(h => assetIds.Contains(h.AssetId) && h.Media.Any());
        var current = await withPhotos
            .Where(h => !withPhotos.Any(n =>
                n.AssetId == h.AssetId
                && (n.ChangedAt > h.ChangedAt || (n.ChangedAt == h.ChangedAt && n.Id.CompareTo(h.Id) > 0))))
            .AsNoTracking()
            .Include(h => h.Media).ThenInclude(m => m.MediaAsset)
            .Select(h => new
            {
                History = h,
                IsLatest = !all.Any(n =>
                    n.AssetId == h.AssetId
                    && (n.ChangedAt > h.ChangedAt || (n.ChangedAt == h.ChangedAt && n.Id.CompareTo(h.Id) > 0)))
            })
            .ToListAsync(cancellationToken);

        return current.ToDictionary(
            x => x.History.AssetId,
            x => x.History.ToCurrentPhotosResponse(x.IsLatest, storageProvider));
    }

    private string? CoverUrl(RoomRow row) =>
        row.CoverStorageKey is null ? null : storageProvider.GetUrl(row.CoverStorageKey, row.CoverMimeType!);
}
