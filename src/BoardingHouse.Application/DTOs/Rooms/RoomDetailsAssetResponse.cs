using System.Diagnostics.CodeAnalysis;
using BoardingHouse.Application.DTOs.RoomAssets;

namespace BoardingHouse.Application.DTOs.Rooms;

public record RoomDetailsAssetResponse : RoomAssetResponse
{
    public RoomDetailsAssetResponse() { }

    [SetsRequiredMembers]
    public RoomDetailsAssetResponse(RoomAssetResponse asset) : base(asset) { }

    public RoomAssetCurrentPhotosResponse? CurrentPhotos { get; init; }
}
