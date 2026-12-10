using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class RoleScopeDbValueConverter
{
    public static readonly ValueConverter<RoleScope, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<RoleScope, string>
        {
            [RoleScope.Platform] = "PLATFORM",
            [RoleScope.Organization] = "ORGANIZATION"
        }
    );
}
