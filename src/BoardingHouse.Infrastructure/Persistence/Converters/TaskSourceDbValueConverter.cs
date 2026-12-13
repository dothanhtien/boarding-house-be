using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class TaskSourceDbValueConverter
{
    public static readonly ValueConverter<TaskSource, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<TaskSource, string>
        {
            [TaskSource.System] = "SYSTEM",
            [TaskSource.Manual] = "MANUAL"
        });
}
