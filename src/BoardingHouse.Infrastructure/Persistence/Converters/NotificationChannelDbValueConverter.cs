using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class NotificationChannelDbValueConverter
{
    public static readonly ValueConverter<NotificationChannel, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<NotificationChannel, string>
        {
            [NotificationChannel.InApp] = "IN_APP",
            [NotificationChannel.Email] = "EMAIL",
            [NotificationChannel.Push] = "PUSH",
            [NotificationChannel.Sms] = "SMS"
        });
}
