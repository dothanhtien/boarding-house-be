using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Media;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class StorageProviderDbValueConverter
{
    public static readonly ValueConverter<StorageProvider, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<StorageProvider, string>
        {
            [StorageProvider.Cloudinary] = "CLOUDINARY"
        });
}
