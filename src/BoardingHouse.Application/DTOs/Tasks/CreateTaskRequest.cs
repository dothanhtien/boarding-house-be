using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.DTOs.Tasks;

public record CreateTaskRequest
{
    public Guid? OrganizationId { get; init; }
    public Guid? PropertyId { get; init; }
    public Guid? RoomId { get; init; }
    public string Title { get; init; } = null!;
    public string? Description { get; init; }
    public TaskPriority Priority { get; init; } = TaskPriority.Normal;
    public DateOnly? DueDate { get; init; }
    public Guid? AssigneeId { get; init; }
}
