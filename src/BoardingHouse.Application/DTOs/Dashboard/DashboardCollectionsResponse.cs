namespace BoardingHouse.Application.DTOs.Dashboard;

public record DashboardCollectionsResponse
{
    public required int ConfirmedCount { get; init; }
    public required decimal CollectedAmount { get; init; }
    public required int AwaitingConfirmationCount { get; init; }
    public required decimal AwaitingConfirmationAmount { get; init; }
}
