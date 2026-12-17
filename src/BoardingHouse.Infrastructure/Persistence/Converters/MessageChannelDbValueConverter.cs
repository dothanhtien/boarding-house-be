using BoardingHouse.Domain.Messaging;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class MessageChannelDbValueConverter
{
    public static readonly ValueConverter<MessageChannel, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<MessageChannel, string>
        {
            [MessageChannel.Email] = "EMAIL"
        });
}
