namespace BoardingHouse.Domain.Common;

// The days one invoice pays rent for: from the day of the month the lease started to the day before it in the next
// month. The billing month is the one the period starts in: 2026-06 is 16/06 – 15/07 for a lease that started on a 16th
public readonly record struct BillingPeriod(DateOnly From, DateOnly To)
{
    public static BillingPeriod Of(BillingMonth month, DateOnly leaseStartDate) =>
        new(month.DayOrLast(leaseStartDate.Day), LastDayOf(month, leaseStartDate));

    // 9999-12 has no next month, and a request may ask for it
    private static DateOnly LastDayOf(BillingMonth month, DateOnly leaseStartDate) =>
        month.LastDay == DateOnly.MaxValue
            ? DateOnly.MaxValue
            : month.AddMonths(1).DayOrLast(leaseStartDate.Day).AddDays(-1);

    public static BillingPeriod Containing(DateOnly day, DateOnly leaseStartDate)
    {
        var month = BillingMonth.Of(day);
        var period = Of(month, leaseStartDate);

        return day >= period.From ? period : Of(month.AddMonths(-1), leaseStartDate);
    }
}
