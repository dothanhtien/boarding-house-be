using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.UnitTests.Entities;

public class LeaseExpiryNoticeTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);

    [Theory]
    [InlineData(-1, null)]
    [InlineData(0, 7)]
    [InlineData(7, 7)]
    [InlineData(8, 30)]
    [InlineData(30, 30)]
    [InlineData(31, null)]
    public void MilestoneFor_ReturnsTheLastMilestoneReached(int daysLeft, int? expected) =>
        Assert.Equal(expected, LeaseExpiryNotice.MilestoneFor(Today.AddDays(daysLeft), Today));
}
