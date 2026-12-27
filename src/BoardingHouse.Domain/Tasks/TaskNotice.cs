using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Tasks;

public class TaskNotice : Entity, IAggregateRoot
{
    // Without a limit, the first run would notify about every old overdue task
    public const int OverdueWindowDays = 7;

    public Guid TaskId { get; private set; }
    public TaskNoticeKind Kind { get; private set; }
    public DateOnly DueDate { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private TaskNotice() { }

    public static TaskNotice Record(Guid taskId, TaskNoticeKind kind, DateOnly dueDate, DateTimeOffset now) =>
        new() { TaskId = taskId, Kind = kind, DueDate = dueDate, CreatedAt = now };

    public static TaskNoticeKind? KindFor(DateOnly dueDate, DateOnly? snoozedUntil, DateOnly today)
    {
        if (dueDate >= today)
        {
            return dueDate == today ? TaskNoticeKind.DueToday : null;
        }

        // A snooze may end long after the due date
        var overdueSince = snoozedUntil > dueDate ? snoozedUntil.Value : dueDate;
        return overdueSince >= today.AddDays(-OverdueWindowDays) ? TaskNoticeKind.Overdue : null;
    }
}
