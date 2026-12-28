namespace BoardingHouse.Application.DTOs.Tasks;

public record TaskSummaryResponse
{
    public required int Open { get; init; }
    public required int Overdue { get; init; }
    public required int DueToday { get; init; }
    public required int AssignedToMe { get; init; }
    public required Dictionary<string, int> ByKind { get; init; }
}
