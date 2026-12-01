namespace BoardingHouse.Application.DTOs.Dashboard;

public record DashboardMonthlyRevenueResponse
{
    public required DateOnly Month { get; init; }
    public required decimal InvoicedAmount { get; init; }
    public required decimal CollectedAmount { get; init; }
    public required decimal OutstandingAmount { get; init; }
}
