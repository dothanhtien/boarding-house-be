using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Notifications;

namespace BoardingHouse.Application.Services;

public interface INotificationService
{
    Task<PagedResult<NotificationResponse>> GetMyNotificationsAsync(
        NotificationListQuery query, CancellationToken cancellationToken = default);

    Task<UnreadNotificationCountResponse> CountMyUnreadAsync(CancellationToken cancellationToken = default);

    Task MarkReadAsync(Guid id, CancellationToken cancellationToken = default);

    Task MarkAllReadAsync(CancellationToken cancellationToken = default);
}
