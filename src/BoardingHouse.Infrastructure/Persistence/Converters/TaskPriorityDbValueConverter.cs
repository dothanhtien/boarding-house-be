using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class TaskPriorityDbValueConverter
{
    public static readonly ValueConverter<TaskPriority, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<TaskPriority, string>
        {
            [TaskPriority.Low] = "LOW",
            [TaskPriority.Normal] = "NORMAL",
            [TaskPriority.High] = "HIGH",
            [TaskPriority.Urgent] = "URGENT"
        });
}
