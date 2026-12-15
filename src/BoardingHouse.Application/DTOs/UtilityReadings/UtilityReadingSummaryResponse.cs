using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Application.DTOs.UtilityReadings;

public record UtilityReadingSummaryResponse
{
    public required Guid Id { get; init; }
    public required UtilityReadingType Type { get; init; }
    public required DateOnly ReadOn { get; init; }
    public DateOnly? ReadingMonth { get; init; }            // Null for a move-in / move-out reading
    public required decimal CurrentValue { get; init; }
}
