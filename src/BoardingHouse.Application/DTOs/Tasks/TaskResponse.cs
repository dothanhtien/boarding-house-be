using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.DTOs.Tasks;

public record TaskResponse
{
    public required Guid Id { get; init; }
    public required Guid OrganizationId { get; init; }
    public required string Kind { get; init; }
    public required TaskSource Source { get; init; }
    public required string Title { get; init; }
    public required string? Description { get; init; }
    public required TaskItemStatus Status { get; init; }
    public required TaskPriority Priority { get; init; }
    public required DateOnly? DueDate { get; init; }
    // Open and due before today (UTC)
    public required bool IsOverdue { get; init; }
    public required DateOnly? SnoozedUntil { get; init; }
    public required Guid? PropertyId { get; init; }
    public required string? PropertyName { get; init; }
    public required Guid? RoomId { get; init; }
    public required string? RoomNumber { get; init; }
    public required TaskAssigneeResponse? Assignee { get; init; }
    public required string? EntityType { get; init; }
    public required Guid? EntityId { get; init; }
    public required IReadOnlyDictionary<string, string> Metadata { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DateTimeOffset? ClosedAt { get; init; }
}
