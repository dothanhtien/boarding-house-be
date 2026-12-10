using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Invoicing;

// The part of a billing month a lease is billed for, prorated by days
public sealed record BillablePeriod(DateOnly From, DateOnly To, int Days, int DaysInMonth)
{
    public bool IsFullMonth => Days == DaysInMonth;

    public string Suffix => IsFullMonth ? "" : $" ({Days}/{DaysInMonth} days)";

    public decimal Prorate(decimal monthlyAmount) => Money.Round(IsFullMonth ? monthlyAmount : monthlyAmount * Days / DaysInMonth);

    public static BillablePeriod Of(BillingMonth month, DateOnly startDate, DateOnly? lastDayOfStay)
    {
        var from = startDate > month.FirstDay ? startDate : month.FirstDay;
        var to = lastDayOfStay is { } last && last < month.LastDay ? last : month.LastDay;

        return new BillablePeriod(from, to, to.DayNumber - from.DayNumber + 1, month.LastDay.Day);
    }
}
