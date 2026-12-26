using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class NotificationAudienceDbValueConverter
{
    public static readonly ValueConverter<NotificationAudience, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<NotificationAudience, string>
        {
            [NotificationAudience.Manage] = "MANAGE",
            [NotificationAudience.Tenant] = "TENANT"
        });
}
