using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class MessageBodyFormatDbValueConverter
{
    public static readonly ValueConverter<MessageBodyFormat, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<MessageBodyFormat, string>
        {
            [MessageBodyFormat.Html] = "HTML",
            [MessageBodyFormat.Text] = "TEXT"
        });
}
