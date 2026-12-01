namespace BoardingHouse.Application.DTOs.Dashboard;

public record DashboardLeasesResponse
{
    public required int Active { get; init; }
    public required int Draft { get; init; }
    public required int ExpiringSoon { get; init; }
    public required List<DashboardExpiringLeaseResponse> ExpiringLeases { get; init; }
}
