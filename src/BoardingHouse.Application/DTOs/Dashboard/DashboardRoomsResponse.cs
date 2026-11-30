namespace BoardingHouse.Application.DTOs.Dashboard;

public record DashboardRoomsResponse
{
    public required int Total { get; init; }
    public required int Available { get; init; }
    public required int Reserved { get; init; }
    public required int Occupied { get; init; }
    public required int Maintenance { get; init; }
    public required decimal OccupancyRate { get; init; }
}
