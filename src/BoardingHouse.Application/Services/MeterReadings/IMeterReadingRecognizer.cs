namespace BoardingHouse.Application.Services.MeterReadings;

public interface IMeterReadingRecognizer
{
    /// <summary>
    /// Reads the digits inside the frame. Null when no number can be read: an expected outcome, not an error.
    /// </summary>
    Task<RecognizedMeterReading?> RecognizeAsync(
        Stream image, MeterFrame frame, CancellationToken cancellationToken = default);
}

public readonly record struct RecognizedMeterReading(decimal Value, bool IsReliable);

/// <summary>
/// The rectangle around the counter's whole digits, in pixels of the photo as a viewer shows it (EXIF rotation applied).
/// </summary>
public readonly record struct MeterFrame(int X, int Y, int Width, int Height);
