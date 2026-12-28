using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.UnitTests.Entities;

public class TaskNoticeTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);

    [Theory]
    [InlineData(1, null)]
    [InlineData(0, TaskNoticeKind.DueToday)]
    [InlineData(-1, TaskNoticeKind.Overdue)]
    [InlineData(-7, TaskNoticeKind.Overdue)]
    [InlineData(-8, null)]
    public void KindFor_LeavesOutTasksMissedLongAgo(int daysUntilDue, TaskNoticeKind? expected) =>
        Assert.Equal(expected, TaskNotice.KindFor(Today.AddDays(daysUntilDue), snoozedUntil: null, Today));

    [Theory]
    [InlineData(0, TaskNoticeKind.Overdue)]
    [InlineData(-7, TaskNoticeKind.Overdue)]
    [InlineData(-8, null)]
    public void KindFor_CountsFromTheEndOfTheSnooze(int daysUntilSnoozeEnds, TaskNoticeKind? expected) =>
        Assert.Equal(expected, TaskNotice.KindFor(Today.AddDays(-30), Today.AddDays(daysUntilSnoozeEnds), Today));
}
