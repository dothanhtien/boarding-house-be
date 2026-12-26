namespace BoardingHouse.Api.DTOs.UtilityReadings;

public record RecognizeUtilityReadingRequest
{
    public Guid? ServiceId { get; init; }
    public IFormFile? File { get; init; }

    // Whole pixels, not fractions: form values are parsed with the server's culture, where "0.25" may be 25
    public int? FrameX { get; init; }
    public int? FrameY { get; init; }
    public int? FrameWidth { get; init; }
    public int? FrameHeight { get; init; }
}
