namespace BoardingHouse.Application.DTOs.Rooms;

public record CreateRoomAmenityRequest
{
    public required string Name { get; init; }
    public int? Quantity { get; init; }

    public string? Icon { get; init; }
}
