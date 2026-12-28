using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class TaskItemStatusDbValueConverter
{
    public static readonly ValueConverter<TaskItemStatus, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<TaskItemStatus, string>
        {
            [TaskItemStatus.Open] = "OPEN",
            [TaskItemStatus.InProgress] = "IN_PROGRESS",
            [TaskItemStatus.Done] = "DONE",
            [TaskItemStatus.Resolved] = "RESOLVED",
            [TaskItemStatus.Cancelled] = "CANCELLED"
        });
}
