namespace BoardingHouse.Application.DTOs.Dashboard;

public record DashboardRevenueQuery
{
    public const int DefaultMonths = 6;
    public const int MaxMonths = 24;

    public static readonly DateOnly LatestMonth = DashboardSummaryQuery.LatestMonth;
    public static readonly DateOnly EarliestToWithoutFrom = DateOnly.MinValue.AddMonths(DefaultMonths - 1);

    public Guid? OrganizationId { get; init; }
    public Guid? PropertyId { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
}
