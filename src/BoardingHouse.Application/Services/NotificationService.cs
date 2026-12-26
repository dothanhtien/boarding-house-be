using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Notifications;
using BoardingHouse.Application.Queries;

namespace BoardingHouse.Application.Services;

public class NotificationService(
    INotificationQueries notificationQueries,
    ICurrentUserAccessor currentUserAccessor) : INotificationService
{
    private Guid CurrentUserId => currentUserAccessor.RequiredUser.Id;

    public Task<PagedResult<NotificationResponse>> GetMyNotificationsAsync(
        NotificationListQuery query, CancellationToken cancellationToken = default) =>
        notificationQueries.SearchAsync(CurrentUserId, query, cancellationToken);
}
