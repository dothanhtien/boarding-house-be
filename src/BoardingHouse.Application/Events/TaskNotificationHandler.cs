using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.Events;

public class TaskNotificationHandler(
    INotificationRecipientQueries recipientQueries,
    INotificationPublisher notificationPublisher) : IDomainEventHandler<TaskAssigned>
{
    public async Task HandleAsync(TaskAssigned domainEvent, CancellationToken cancellationToken)
    {
        var task = domainEvent.Task;
        var room = task.RoomId is { } roomId ? await recipientQueries.GetRoomAsync(roomId, cancellationToken) : null;

        await notificationPublisher.PublishAsync(
            [domainEvent.AssigneeId],
            TaskMessages.Assigned(task, room),
            [NotificationChannel.InApp],
            task.OrganizationId,
            cancellationToken);
    }
}
