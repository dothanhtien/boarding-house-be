using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Notifications;
using static BoardingHouse.Application.Services.Notifications.VietnameseFormat;

namespace BoardingHouse.Application.Services.Notifications;

public static class LeaseMessages
{
    public static NotificationMessage ExpiringForManagers(Lease lease, DateOnly endDate, NotificationRoom room, DateOnly today) =>
        Expiring(NotificationAudience.Manage, lease, endDate, room, today, "Renew it or plan the move-out.");

    public static NotificationMessage ExpiringForTenant(Lease lease, DateOnly endDate, NotificationRoom room, DateOnly today) =>
        Expiring(NotificationAudience.Tenant, lease, endDate, room, today, "Contact your landlord to renew it or to move out.");

    private static NotificationMessage Expiring(
        NotificationAudience audience, Lease lease, DateOnly endDate, NotificationRoom room, DateOnly today, string advice)
    {
        var daysLeft = endDate.DayNumber - today.DayNumber;
        var remaining = daysLeft switch
        {
            0 => "today",
            1 => "1 day left",
            _ => $"{daysLeft} days left"
        };

        return new NotificationMessage(
            audience,
            $"Lease of room {room.RoomNumber} ends on {Date(endDate)}",
            $"Lease {lease.LeaseCode} ({room.PropertyName}) ends on {Date(endDate)} ({remaining}). {advice}",
            NotificationEntityTypes.Lease,
            lease.Id);
    }
}
