using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Tasks;

public class TaskNotice : Entity, IAggregateRoot
{
    // Without a limit, the first run would notify about every old overdue task
    public const int OverdueWindowDays = 7;

    public Guid TaskId { get; private set; }
    public TaskNoticeKind Kind { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private TaskNotice() { }

    public static TaskNotice Record(Guid taskId, TaskNoticeKind kind, DateTimeOffset now) =>
        new() { TaskId = taskId, Kind = kind, CreatedAt = now };

    public static TaskNoticeKind? KindFor(DateOnly dueDate, DateOnly today) => (today.DayNumber - dueDate.DayNumber) switch
    {
        0 => TaskNoticeKind.DueToday,
        > 0 and <= OverdueWindowDays => TaskNoticeKind.Overdue,
        _ => null
    };
}
