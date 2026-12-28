using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.DTOs.Tasks;

public record TaskStatusHistoryResponse
{
    public required TaskItemStatus? OldStatus { get; init; }
    public required TaskItemStatus NewStatus { get; init; }
    public required string? Reason { get; init; }
    // Null = the system
    public required Guid? ChangedBy { get; init; }
    public required string? ChangedByName { get; init; }
    public required DateTimeOffset ChangedAt { get; init; }
}
