using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Domain.Tasks;
using static BoardingHouse.Application.Services.Notifications.VietnameseFormat;

namespace BoardingHouse.Application.Services.Notifications;

public static class TaskMessages
{
    public static NotificationMessage Assigned(TaskItem task, NotificationRoom? room) =>
        Build("Task assigned to you", task, room);

    public static NotificationMessage Due(TaskItem task, TaskNoticeKind kind, NotificationRoom? room) =>
        Build(kind == TaskNoticeKind.DueToday ? "Task due today" : "Overdue task", task, room);

    private static NotificationMessage Build(string prefix, TaskItem task, NotificationRoom? room)
    {
        string?[] details =
        [
            room is null ? null : $"Room {room.RoomNumber} ({room.PropertyName})",
            task.DueDate is { } dueDate ? $"Due {Date(dueDate)}" : null
        ];
        var content = string.Join(". ", details.Where(d => d is not null));

        return new NotificationMessage(
            NotificationAudience.Manage,
            $"{prefix}: {task.Title}",
            content.Length == 0 ? null : content,
            NotificationEntityTypes.Task,
            task.Id);
    }
}
