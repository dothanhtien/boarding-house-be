using System.Diagnostics.CodeAnalysis;

namespace BoardingHouse.Application.DTOs.Rooms;

public record RoomDetailsResponse : RoomResponse
{
    public RoomDetailsResponse() { }

    [SetsRequiredMembers]
    public RoomDetailsResponse(RoomResponse room) : base(room) { }

    public List<RoomDetailsAssetResponse> Assets { get; init; } = [];
    public List<RoomMediaResponse> Media { get; init; } = [];
}
