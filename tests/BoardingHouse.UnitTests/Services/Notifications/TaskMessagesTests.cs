using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.UnitTests.Services.Notifications;

public class TaskMessagesTests
{
    private static readonly NotificationRoom Room = new("101", "Hoa Mai House");
    private static readonly DateOnly DueDate = new(2026, 12, 5);

    private static TaskItem SystemTask() => TaskItem.CreateSystem(
        Guid.NewGuid(),
        new TaskSystemDetails(
            TaskKinds.OverdueInvoice, "OVERDUE_INVOICE:1", Guid.NewGuid(), Guid.NewGuid(), "Collect overdue invoice INV-1",
            TaskPriority.Normal, DueDate, TaskEntityTypes.Invoice, Guid.NewGuid(), new Dictionary<string, string>()),
        DateTimeOffset.UtcNow);

    [Fact]
    public void Assigned_SaysWhichRoomAndWhenItIsDue()
    {
        var task = SystemTask();

        var message = TaskMessages.Assigned(task, Room);

        Assert.Equal("Task assigned to you: Collect overdue invoice INV-1", message.Title);
        Assert.Equal("Room 101 (Hoa Mai House). Due 05/12/2026", message.Content);
        Assert.Equal(
            (NotificationAudience.Manage, NotificationEntityTypes.Task, (Guid?)task.Id),
            (message.Audience, message.EntityType, message.EntityId));
    }

    [Fact]
    public void Assigned_ManualTaskWithoutRoomAndDueDate_KeepsItsTitleOnly()
    {
        var task = TaskItem.CreateManual(
            Guid.NewGuid(), null, null, "Buy light bulbs", null, TaskPriority.Normal, null, null, Guid.NewGuid(),
            DateTimeOffset.UtcNow);

        var message = TaskMessages.Assigned(task, room: null);

        Assert.Equal("Task assigned to you: Buy light bulbs", message.Title);
        Assert.Null(message.Content);
    }

    [Theory]
    [InlineData(TaskNoticeKind.DueToday, "Task due today: Collect overdue invoice INV-1")]
    [InlineData(TaskNoticeKind.Overdue, "Overdue task: Collect overdue invoice INV-1")]
    public void Due_SaysWhetherItIsLate(TaskNoticeKind kind, string expected) =>
        Assert.Equal(expected, TaskMessages.Due(SystemTask(), kind, Room).Title);
}
