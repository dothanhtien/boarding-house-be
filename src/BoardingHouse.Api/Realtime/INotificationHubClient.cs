namespace BoardingHouse.Api.Realtime;

public interface INotificationHubClient
{
    // No content on purpose: a connection may outlive a revoked session
    Task NotificationsChanged();
}
