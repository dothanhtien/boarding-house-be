using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;

namespace BoardingHouse.UnitTests.Invoicing;

public class BillablePeriodTests
{
    private static readonly BillingMonth June = BillingMonth.FromFirstDay(new DateOnly(2026, 6, 1));

    [Theory]
    [InlineData("2026-01-01", null, "2026-06-01", "2026-06-30", 30)]         // open-ended, started before
    [InlineData("2026-01-01", "2026-08-31", "2026-06-01", "2026-06-30", 30)] // ends after the month
    [InlineData("2026-06-11", null, "2026-06-11", "2026-06-30", 20)]         // moved in mid-month
    [InlineData("2026-01-01", "2026-06-20", "2026-06-01", "2026-06-20", 20)] // last day mid-month
    [InlineData("2026-06-10", "2026-06-19", "2026-06-10", "2026-06-19", 10)] // whole stay inside the month
    [InlineData("2026-06-30", null, "2026-06-30", "2026-06-30", 1)]          // moved in on the last day
    public void Of_ClampsTheStayToTheMonth(
        string startDate, string? lastDayOfStay, string expectedFrom, string expectedTo, int expectedDays)
    {
        var period = BillablePeriod.Of(
            June, DateOnly.Parse(startDate), lastDayOfStay is null ? null : DateOnly.Parse(lastDayOfStay));

        Assert.Equal(
            new BillablePeriod(DateOnly.Parse(expectedFrom), DateOnly.Parse(expectedTo), expectedDays, DaysInMonth: 30),
            period);
    }

    [Fact]
    public void FullMonth_HasNoSuffixAndBillsTheWholeAmount()
    {
        var period = BillablePeriod.Of(June, new DateOnly(2026, 1, 1), lastDayOfStay: null);

        Assert.True(period.IsFullMonth);
        Assert.Equal("", period.Suffix);
        Assert.Equal(3_000_000m, period.Prorate(3_000_000m));
    }

    [Fact]
    public void PartialMonth_ShowsTheDaysInTheSuffix()
    {
        var period = BillablePeriod.Of(June, new DateOnly(2026, 6, 11), lastDayOfStay: null);

        Assert.False(period.IsFullMonth);
        Assert.Equal(" (20/30 days)", period.Suffix);
    }

    [Theory]
    [InlineData(20, 3_000_000, 2_000_000)]
    [InlineData(10, 1_000_000, 333_333)] // 333,333.33 rounded
    [InlineData(1, 45, 2)]               // 1.5 rounded away from zero
    public void Prorate_PartialMonth_ChargesTheDaysAndRounds(int days, int monthlyAmount, int expected)
    {
        var period = new BillablePeriod(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, days), days, DaysInMonth: 30);

        Assert.Equal(expected, period.Prorate(monthlyAmount));
    }
}
