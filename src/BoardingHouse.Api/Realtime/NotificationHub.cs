using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace BoardingHouse.Api.Realtime;

[Authorize]
public sealed class NotificationHub : Hub<INotificationHubClient>
{
    public const string Path = "/hubs/notifications";
}
