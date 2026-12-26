using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Notifications;
using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Queries;

public class NotificationQueries(AppDbContext context) : INotificationQueries
{
    public Task<PagedResult<NotificationResponse>> SearchAsync(
        Guid userId, NotificationListQuery query, CancellationToken cancellationToken = default)
    {
        var notifications = InAppOf(userId);
        if (query.UnreadOnly)
        {
            notifications = notifications.Where(n => !n.IsRead);
        }

        return notifications.ToPagedResultAsync(query, n => n.CreatedAt, SortOrder.Desc, Project, cancellationToken);
    }

    public Task<int> CountUnreadAsync(Guid userId, CancellationToken cancellationToken = default) =>
        InAppOf(userId).CountAsync(n => !n.IsRead, cancellationToken);

    // Every organization of the user on purpose: the bell is shared by both workspaces
    private IQueryable<Notification> InAppOf(Guid userId) =>
        context.Notifications.Where(n => n.UserId == userId && n.Channel == NotificationChannel.InApp);

    private static IQueryable<NotificationResponse> Project(IQueryable<Notification> notifications) =>
        notifications.Select(n => new NotificationResponse
        {
            Id = n.Id,
            OrganizationId = n.OrganizationId,
            Audience = n.Audience,
            Title = n.Title,
            Content = n.Content,
            EntityType = n.EntityType,
            EntityId = n.EntityId,
            IsRead = n.IsRead,
            ReadAt = n.ReadAt,
            CreatedAt = n.CreatedAt
        });
}
