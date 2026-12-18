using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class MessageDeliveryStatusDbValueConverter
{
    public static readonly ValueConverter<MessageDeliveryStatus, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<MessageDeliveryStatus, string>
        {
            [MessageDeliveryStatus.Sent] = "SENT",
            [MessageDeliveryStatus.Failed] = "FAILED",
            [MessageDeliveryStatus.Simulated] = "SIMULATED"
        });
}
