using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Notifications;

namespace BoardingHouse.Application.Queries;

public interface INotificationQueries
{
    Task<PagedResult<NotificationResponse>> SearchAsync(
        Guid userId, NotificationListQuery query, CancellationToken cancellationToken = default);

    Task<int> CountUnreadAsync(Guid userId, CancellationToken cancellationToken = default);
}
