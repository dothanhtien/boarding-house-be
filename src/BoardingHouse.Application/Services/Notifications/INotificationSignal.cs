namespace BoardingHouse.Application.Services.Notifications;

// Call it through IUnitOfWork.AfterCommit: a tab that reads before the commit sees nothing new
public interface INotificationSignal
{
    Task NotificationsChangedAsync(IReadOnlyCollection<Guid> userIds);
}
