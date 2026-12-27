using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Notifications;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;

namespace BoardingHouse.Application.Services;

public class NotificationService(
    INotificationQueries notificationQueries,
    INotificationRepository notificationRepository,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor) : INotificationService
{
    private Guid CurrentUserId => currentUserAccessor.RequiredUser.Id;

    public Task<PagedResult<NotificationResponse>> GetMyNotificationsAsync(
        NotificationListQuery query, CancellationToken cancellationToken = default) =>
        notificationQueries.SearchAsync(CurrentUserId, query, cancellationToken);

    public async Task<UnreadNotificationCountResponse> CountMyUnreadAsync(CancellationToken cancellationToken = default) =>
        new(await notificationQueries.CountUnreadAsync(CurrentUserId, cancellationToken));

    public Task MarkReadAsync(Guid id, CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var notification = await notificationRepository.GetInAppForUpdateAsync(id, CurrentUserId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Notification(id));

            notification.MarkRead(DateTimeOffset.UtcNow);
        }, cancellationToken);

    public Task MarkAllReadAsync(CancellationToken cancellationToken = default) =>
        notificationRepository.MarkAllReadAsync(CurrentUserId, DateTimeOffset.UtcNow, cancellationToken);
}
