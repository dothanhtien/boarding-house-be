namespace BoardingHouse.Application.DTOs.Dashboard;

public record DashboardSummaryQuery
{
    public const int DefaultExpiringWithinDays = 30;
    public const int MaxExpiringWithinDays = 90;

    public Guid? OrganizationId { get; init; }
    public Guid? PropertyId { get; init; }
    public DateOnly? Month { get; init; }
    public int ExpiringWithinDays { get; init; } = DefaultExpiringWithinDays;
}
