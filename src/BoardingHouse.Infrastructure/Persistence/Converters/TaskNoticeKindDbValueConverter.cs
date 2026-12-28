using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

public static class TaskNoticeKindDbValueConverter
{
    public static readonly ValueConverter<TaskNoticeKind, string> Instance = EnumDbValueConverter.Create(
        new Dictionary<TaskNoticeKind, string>
        {
            [TaskNoticeKind.DueToday] = "DUE_TODAY",
            [TaskNoticeKind.Overdue] = "OVERDUE"
        });
}
