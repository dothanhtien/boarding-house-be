using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Application.DTOs.UtilityReadings;

public record RecordRoomUtilityReadingsRequest
{
    public const int MaxItems = 20;

    public required UtilityReadingType Type { get; init; }
    public DateOnly? ReadOn { get; init; }
    public DateOnly? ReadingMonth { get; init; }
    public Guid? LeaseId { get; init; }
    public required List<RecordRoomUtilityReadingItemRequest> Items { get; init; }
}
