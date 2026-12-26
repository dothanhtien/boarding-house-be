using BoardingHouse.Application.DTOs.UtilityReadings;
using BoardingHouse.Application.Services.MeterReadings;

namespace BoardingHouse.UnitTests.Services.MeterReadings;

public class MeterReadingSuggestionTests
{
    [Theory]
    [InlineData(150, null)]
    [InlineData(150, 150)]
    [InlineData(150, 100)]
    [InlineData(150, 0)]
    public void Of_ReliableAndPlausible_IsHighConfidence(int value, int? previousValue)
    {
        var suggestion = MeterReadingSuggestion.Of(new RecognizedMeterReading(value, IsReliable: true), previousValue);

        Assert.Equal(new MeterReadingSuggestion(value, MeterReadingConfidence.High, null), suggestion);
    }

    [Fact]
    public void Of_NotReliable_IsLowConfidenceWithoutIssue()
    {
        var suggestion = MeterReadingSuggestion.Of(new RecognizedMeterReading(150, IsReliable: false), 100);

        Assert.Equal(new MeterReadingSuggestion(150, MeterReadingConfidence.Low, null), suggestion);
    }

    [Theory]
    [InlineData(99, MeterReadingSuggestionIssue.LowerThanPrevious)]
    [InlineData(1000, MeterReadingSuggestionIssue.MuchHigherThanPrevious)]
    public void Of_ImplausibleNextToThePreviousReading_KeepsTheValueWithLowConfidence(int value, MeterReadingSuggestionIssue issue)
    {
        var suggestion = MeterReadingSuggestion.Of(new RecognizedMeterReading(value, IsReliable: true), 100);

        Assert.Equal(new MeterReadingSuggestion(value, MeterReadingConfidence.Low, issue), suggestion);
    }

    [Fact]
    public void Of_SameWholePartAsAPreviousReadingWithDecimals_SuggestsThePreviousReading()
    {
        var suggestion = MeterReadingSuggestion.Of(new RecognizedMeterReading(1234, IsReliable: true), 1234.5m);

        Assert.Equal(new MeterReadingSuggestion(1234.5m, MeterReadingConfidence.Low, null), suggestion);
    }

    [Fact]
    public void Of_BelowTheWholePartOfThePreviousReading_IsLowerThanPrevious()
    {
        var suggestion = MeterReadingSuggestion.Of(new RecognizedMeterReading(1233, IsReliable: true), 1234.5m);

        Assert.Equal(
            new MeterReadingSuggestion(1233, MeterReadingConfidence.Low, MeterReadingSuggestionIssue.LowerThanPrevious), suggestion);
    }

    [Fact]
    public void Of_NothingRecognized_IsUnreadable()
    {
        var suggestion = MeterReadingSuggestion.Of(null, 100);

        Assert.Equal(new MeterReadingSuggestion(null, null, MeterReadingSuggestionIssue.Unreadable), suggestion);
    }
}
