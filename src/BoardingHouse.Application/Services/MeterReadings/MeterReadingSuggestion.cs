using BoardingHouse.Application.DTOs.UtilityReadings;

namespace BoardingHouse.Application.Services.MeterReadings;

public readonly record struct MeterReadingSuggestion(
    decimal? Value, MeterReadingConfidence? Confidence, MeterReadingSuggestionIssue? Issue)
{
    public static MeterReadingSuggestion Of(RecognizedMeterReading? recognized, decimal? previousValue)
    {
        if (recognized is not { } reading)
        {
            return new MeterReadingSuggestion(null, null, MeterReadingSuggestionIssue.Unreadable);
        }

        // Only whole digits are read, so 1234 may still be 1234.8. Saving a value below the previous one is refused
        if (previousValue is { } previous && reading.Value < previous && reading.Value == decimal.Floor(previous))
        {
            return new MeterReadingSuggestion(previous, MeterReadingConfidence.Low, null);
        }

        MeterReadingSuggestionIssue? issue = null;
        if (reading.Value < previousValue)
        {
            issue = MeterReadingSuggestionIssue.LowerThanPrevious;
        }
        // One digit too many (a red decimal digit left in the frame) multiplies the reading by ten
        else if (previousValue > 0 && reading.Value >= previousValue * 10)
        {
            issue = MeterReadingSuggestionIssue.MuchHigherThanPrevious;
        }

        var confidence = reading.IsReliable && issue is null ? MeterReadingConfidence.High : MeterReadingConfidence.Low;
        return new MeterReadingSuggestion(reading.Value, confidence, issue);
    }
}
