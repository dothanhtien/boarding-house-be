using System.Linq.Expressions;
using BoardingHouse.Application.DTOs.RoomAssetConditionHistories;
using BoardingHouse.Application.DTOs.RoomAssets;
using BoardingHouse.Application.DTOs.Rooms;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Domain.Properties;

namespace BoardingHouse.Application.Mappings;

public static class RoomResponseMappings
{
    public static readonly Expression<Func<Room, RoomResponse>> Projection = r => new RoomResponse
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
        // The query filter hides removed amenities in SQL; the Where does it for the compiled mapping
        Amenities = r.Amenities
            .Where(a => a.DeletedAt == null)
            .OrderBy(a => a.Name)
            .ThenBy(a => a.CreatedAt)
            .ThenBy(a => a.Id)
            .Select(a => new RoomAmenityResponse { Id = a.Id, Name = a.Name, Quantity = a.Quantity, Icon = a.Icon })
            .ToList()
    };

    private static readonly Func<Room, RoomResponse> Map = Projection.Compile();

    public static RoomDetailsResponse ToNewRoomResponse(this Room room) => new(Map(room));

    public static RoomAssetResponse ToResponse(this RoomAsset asset) => new()
    {
        Id = asset.Id,
        RoomId = asset.RoomId,
        Name = asset.Name,
        Quantity = asset.Quantity,
        PurchaseDate = asset.PurchaseDate,
        PurchaseUnitPrice = asset.PurchaseUnitPrice,
        Condition = asset.Condition,
        Note = asset.Note,
        SplitFromAssetId = asset.SplitFromAssetId,
        CreatedAt = asset.CreatedAt,
        UpdatedAt = asset.UpdatedAt
    };

    public static RoomDetailsAssetResponse ToDetailsResponse(
        this RoomAsset asset, RoomAssetCurrentPhotosResponse? currentPhotos) =>
        new(asset.ToResponse()) { CurrentPhotos = currentPhotos };

    public static RoomAssetConditionHistoryResponse ToResponse(
        this RoomAssetConditionHistory history, IStorageProvider storageProvider) => new()
        {
            Id = history.Id,
            AssetId = history.AssetId,
            OldCondition = history.OldCondition,
            NewCondition = history.NewCondition,
            Note = history.Note,
            ChangedBy = history.ChangedBy,
            ChangedAt = history.ChangedAt,
            UpdatedAt = history.UpdatedAt,
            UpdatedBy = history.UpdatedBy,
            Media = history.Media.ToMediaResponses(storageProvider)
        };
}
