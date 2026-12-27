using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Services.Notifications;

// Same routes as the frontend: change them together
public static class NotificationLinks
{
    public static string? Build(string portalBaseUrl, Notification notification)
    {
        var path = (notification.Audience, notification.EntityType) switch
        {
            (NotificationAudience.Tenant, NotificationEntityTypes.Invoice) => "tenant-portal/invoices",
            (NotificationAudience.Tenant, NotificationEntityTypes.Lease) => "tenant-portal/leases",
            (NotificationAudience.Manage, NotificationEntityTypes.Lease) => "leases",
            _ => null
        };

        return path is null ? null : $"{portalBaseUrl.TrimEnd('/')}/{path}/{notification.EntityId}";
    }
}
