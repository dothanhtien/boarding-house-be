using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class MessageKindDbValueConverter
{
    public static readonly ValueConverter<MessageKind, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<MessageKind, string>
        {
            [MessageKind.EmailVerification] = "EMAIL_VERIFICATION",
            [MessageKind.EmailConfirmation] = "EMAIL_CONFIRMATION",
            [MessageKind.PasswordReset] = "PASSWORD_RESET",
            [MessageKind.Notification] = "NOTIFICATION"
        });
}
