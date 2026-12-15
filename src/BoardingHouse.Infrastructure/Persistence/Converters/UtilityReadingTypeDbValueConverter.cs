using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class UtilityReadingTypeDbValueConverter
{
    public static readonly ValueConverter<UtilityReadingType, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<UtilityReadingType, string>
        {
            [UtilityReadingType.Periodic] = "PERIODIC",
            [UtilityReadingType.MoveIn] = "MOVE_IN",
            [UtilityReadingType.MoveOut] = "MOVE_OUT"
        }
    );
}
