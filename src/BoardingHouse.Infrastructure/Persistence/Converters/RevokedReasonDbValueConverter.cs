using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class RevokedReasonDbValueConverter
{
    public static readonly ValueConverter<RevokedReason, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<RevokedReason, string>
        {
            [RevokedReason.Rotation] = "ROTATION",
            [RevokedReason.Logout] = "LOGOUT",
            [RevokedReason.Suspicious] = "SUSPICIOUS",
            [RevokedReason.PasswordChanged] = "PASSWORD_CHANGED",
            [RevokedReason.PasswordReset] = "PASSWORD_RESET",
            [RevokedReason.AccountDeactivated] = "ACCOUNT_DEACTIVATED"
        });
}
