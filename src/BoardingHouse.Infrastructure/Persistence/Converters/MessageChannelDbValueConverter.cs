using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class MessageChannelDbValueConverter
{
    public static readonly ValueConverter<MessageChannel, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<MessageChannel, string>
        {
            [MessageChannel.Email] = "EMAIL"
        });
}
