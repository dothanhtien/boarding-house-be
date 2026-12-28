using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Tasks;

public class TaskStatusHistory : Entity
{
    public Guid TaskId { get; private set; }
    public TaskItem? TaskItem { get; private set; }

    public TaskItemStatus? OldStatus { get; private set; }
    public TaskItemStatus NewStatus { get; private set; }
    public string? Reason { get; private set; }

    // Null when the system changed the status (sync)
    public Guid? ChangedBy { get; private set; }
    public DateTimeOffset ChangedAt { get; private set; }

    private TaskStatusHistory() { }

    public TaskStatusHistory(
        Guid taskId, TaskItemStatus? oldStatus, TaskItemStatus newStatus, string? reason, Guid? changedBy, DateTimeOffset changedAt)
    {
        TaskId = taskId;
        OldStatus = oldStatus;
        NewStatus = newStatus;
        Reason = reason;
        ChangedBy = changedBy;
        ChangedAt = changedAt;
    }
}
