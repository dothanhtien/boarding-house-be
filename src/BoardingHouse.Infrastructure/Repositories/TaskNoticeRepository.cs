using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class TaskNoticeRepository(AppDbContext context) : ITaskNoticeRepository
{
    // Mirrors TaskNotice.KindFor and TaskItem.IsSnoozed: change them together
    public Task<List<Guid>> ListTaskIdsToNotifyAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        var windowStart = today.AddDays(-TaskNotice.OverdueWindowDays);

        return context.Tasks
            .Where(t => (t.Status == TaskItemStatus.Open || t.Status == TaskItemStatus.InProgress)
                && t.DueDate <= today
                && (t.DueDate >= windowStart || t.SnoozedUntil >= windowStart)
                && (t.SnoozedUntil == null || t.SnoozedUntil <= today)
                && t.Organization!.IsActive
                && !context.TaskNotices.Any(n => n.TaskId == t.Id
                    && n.DueDate == t.DueDate
                    && n.Kind == (t.DueDate == today ? TaskNoticeKind.DueToday : TaskNoticeKind.Overdue)))
            .OrderBy(t => t.DueDate)
            .ThenBy(t => t.Id)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(TaskNotice notice, CancellationToken cancellationToken = default) =>
        await context.TaskNotices.AddAsync(notice, cancellationToken);
}
