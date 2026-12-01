namespace BoardingHouse.Application.DTOs.Dashboard;

public record DashboardExpiringLeaseResponse
{
    public required Guid Id { get; init; }
    public required string LeaseCode { get; init; }
    public required Guid PropertyId { get; init; }
    public required string PropertyName { get; init; }
    public required Guid RoomId { get; init; }
    public required string RoomNumber { get; init; }
    public required DateOnly EndDate { get; init; }
    public required string? RepresentativeName { get; init; }
}
