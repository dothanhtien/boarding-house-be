using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Notifications;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Notifications;

namespace BoardingHouse.Application.Services;

public class NotificationService(
    INotificationQueries notificationQueries,
    INotificationRepository notificationRepository,
    IUnitOfWork unitOfWork,
    INotificationSignal notificationSignal,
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
            SignalAfterCommit();
        }, cancellationToken);

    public Task MarkAllReadAsync(CancellationToken cancellationToken = default) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await notificationRepository.MarkAllReadAsync(CurrentUserId, DateTimeOffset.UtcNow, ct);
            SignalAfterCommit();
        }, cancellationToken);

    private void SignalAfterCommit()
    {
        var userId = CurrentUserId;
        unitOfWork.AfterCommit(() => notificationSignal.NotificationsChangedAsync([userId]));
    }
}
