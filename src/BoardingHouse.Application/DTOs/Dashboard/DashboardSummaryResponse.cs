namespace BoardingHouse.Application.DTOs.Dashboard;

public record DashboardSummaryResponse
{
    public required DateOnly Month { get; init; }
    public required DashboardRoomsResponse Rooms { get; init; }
    public required DashboardLeasesResponse Leases { get; init; }
    public required DashboardBillingResponse Billing { get; init; }
    public required DashboardCollectionsResponse Collections { get; init; }
    public required DashboardReceivablesResponse Receivables { get; init; }
}
