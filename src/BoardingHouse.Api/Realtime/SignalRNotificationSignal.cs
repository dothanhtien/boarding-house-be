using BoardingHouse.Application.Services.Notifications;
using Microsoft.AspNetCore.SignalR;

namespace BoardingHouse.Api.Realtime;

public sealed class SignalRNotificationSignal(IHubContext<NotificationHub, INotificationHubClient> hubContext)
    : INotificationSignal
{
    public Task NotificationsChangedAsync(IReadOnlyCollection<Guid> userIds) =>
        hubContext.Clients.Users(userIds.Select(id => id.ToString())).NotificationsChanged();
}
