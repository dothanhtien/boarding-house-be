namespace BoardingHouse.Domain.Tasks;

public sealed record TaskEdit(
    string Title,
    string? Description,
    DateOnly? DueDate,
    TaskPriority Priority,
    Guid? AssigneeId,
    DateOnly? SnoozedUntil);
