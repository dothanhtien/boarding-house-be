using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class NotificationDeliveryStatusDbValueConverter
{
    public static readonly ValueConverter<NotificationDeliveryStatus, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<NotificationDeliveryStatus, string>
        {
            [NotificationDeliveryStatus.Pending] = "PENDING",
            [NotificationDeliveryStatus.Delivered] = "DELIVERED",
            [NotificationDeliveryStatus.Failed] = "FAILED"
        });
}
