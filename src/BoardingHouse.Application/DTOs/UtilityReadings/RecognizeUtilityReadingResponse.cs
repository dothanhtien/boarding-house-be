namespace BoardingHouse.Application.DTOs.UtilityReadings;

public record RecognizeUtilityReadingResponse
{
    public required Guid ServiceId { get; init; }
    public decimal? SuggestedValue { get; init; }
    public MeterReadingConfidence? Confidence { get; init; }
    public MeterReadingSuggestionIssue? Issue { get; init; }
    public decimal? PreviousValue { get; init; }
}
