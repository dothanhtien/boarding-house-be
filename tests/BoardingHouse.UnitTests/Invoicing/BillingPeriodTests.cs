using BoardingHouse.Domain.Common;

namespace BoardingHouse.UnitTests.Invoicing;

public class BillingPeriodTests
{
    [Theory]
    [InlineData("2026-06-01", "2026-06-16", "2026-06-16", "2026-07-15")]
    [InlineData("2026-12-01", "2026-06-16", "2026-12-16", "2027-01-15")]
    [InlineData("2026-06-01", "2026-06-01", "2026-06-01", "2026-06-30")] // starts on the 1st: a calendar month
    [InlineData("2027-01-01", "2027-01-31", "2027-01-31", "2027-02-27")]
    [InlineData("2027-02-01", "2027-01-31", "2027-02-28", "2027-03-30")]
    [InlineData("2027-03-01", "2027-01-31", "2027-03-31", "2027-04-29")]
    [InlineData("2028-02-01", "2028-01-30", "2028-02-29", "2028-03-29")]
    public void Of_RunsFromTheStartDayToTheDayBeforeTheNextOne(
        string month, string leaseStart, string expectedFrom, string expectedTo) =>
        Assert.Equal(
            new BillingPeriod(DateOnly.Parse(expectedFrom), DateOnly.Parse(expectedTo)),
            BillingPeriod.Of(BillingMonth.Of(DateOnly.Parse(month)), DateOnly.Parse(leaseStart)));

    [Theory]
    [InlineData(1)]
    [InlineData(28)]
    [InlineData(29)]
    [InlineData(30)]
    [InlineData(31)]
    public void Of_LeavesNoGapAndNoOverlapBetweenPeriods(int startDay)
    {
        var start = new DateOnly(2027, 1, startDay);
        var month = BillingMonth.Of(start);
        var expectedFrom = start;

        for (var i = 0; i < 24; i++)
        {
            var period = BillingPeriod.Of(month.AddMonths(i), start);
            Assert.Equal(expectedFrom, period.From);
            expectedFrom = period.To.AddDays(1);
        }
    }

    [Theory]
    [InlineData("2026-07-15", "2026-06-16", "2026-06-16")]
    [InlineData("2026-07-16", "2026-06-16", "2026-07-16")]
    [InlineData("2027-02-27", "2027-01-31", "2027-01-31")]
    [InlineData("2027-02-28", "2027-01-31", "2027-02-28")]
    public void Containing_FindsThePeriodOfADay(string day, string leaseStart, string expectedFrom) =>
        Assert.Equal(
            DateOnly.Parse(expectedFrom),
            BillingPeriod.Containing(DateOnly.Parse(day), DateOnly.Parse(leaseStart)).From);

    [Fact]
    public void Of_LastRepresentableMonth_EndsOnTheLastRepresentableDay()
    {
        var period = BillingPeriod.Of(BillingMonth.Of(DateOnly.MaxValue), new DateOnly(2026, 6, 16));

        Assert.Equal(new BillingPeriod(new DateOnly(9999, 12, 16), DateOnly.MaxValue), period);
    }
}
