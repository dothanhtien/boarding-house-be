using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Tasks;
using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;

namespace BoardingHouse.Infrastructure.Queries;

public class TaskQueries(AppDbContext context) : ITaskQueries
{
    private static readonly Dictionary<string, Expression<Func<TaskItem, object>>> SortableFields =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [""] = t => t.DueDate!,
            ["dueDate"] = t => t.DueDate!,
            ["createdAt"] = t => t.CreatedAt,
            // Stored as text: map to the business order so ascending = most urgent first
            ["priority"] = t => t.Priority == TaskPriority.Urgent ? 0
                : t.Priority == TaskPriority.High ? 1
                : t.Priority == TaskPriority.Normal ? 2
                : 3
        };

    public Task<PagedResult<TaskResponse>> SearchAsync(
        Guid organizationId,
        IReadOnlyCollection<string> kinds,
        TaskListQuery query,
        Guid currentUserId,
        DateOnly today,
        CancellationToken cancellationToken = default)
    {
        var tasks = TasksOf(organizationId, kinds, query.PropertyId);

        tasks = query.Status is { } status
            ? tasks.Where(t => t.Status == status)
            : tasks.Where(t => t.Status == TaskItemStatus.Open || t.Status == TaskItemStatus.InProgress);

        if (!query.IncludeSnoozed)
        {
            tasks = tasks.Where(t => t.SnoozedUntil == null || t.SnoozedUntil <= today);
        }

        var assigneeId = query.AssignedToMe ? currentUserId : query.AssigneeId;
        if (assigneeId is not null)
        {
            tasks = tasks.Where(t => t.AssigneeId == assigneeId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = LikePattern.Contains(query.Search.Trim());
            tasks = tasks.Where(t => EF.Functions.ILike(t.Title, pattern, LikePattern.EscapeCharacter));
        }

        var sortField = SortableFields.GetValueOrDefault(query.SortBy ?? "", SortableFields[""]);

        return tasks.ToPagedResultAsync(query, sortField, query.SortOrder, page => page.Select(ToResponse(today)), cancellationToken);
    }

    public async Task<TaskSummaryResponse> GetSummaryAsync(
        Guid organizationId,
        IReadOnlyCollection<string> kinds,
        Guid? propertyId,
        Guid currentUserId,
        DateOnly today,
        CancellationToken cancellationToken = default)
    {
        var byKind = await TasksOf(organizationId, kinds, propertyId)
            .Where(t => (t.Status == TaskItemStatus.Open || t.Status == TaskItemStatus.InProgress)
                && (t.SnoozedUntil == null || t.SnoozedUntil <= today))
            .GroupBy(t => t.Kind)
            .Select(g => new
            {
                Kind = g.Key,
                Open = g.Count(),
                Overdue = g.Count(t => t.DueDate < today),
                DueToday = g.Count(t => t.DueDate == today),
                Mine = g.Count(t => t.AssigneeId == currentUserId)
            })
            .ToListAsync(cancellationToken);

        return new TaskSummaryResponse
        {
            Open = byKind.Sum(k => k.Open),
            Overdue = byKind.Sum(k => k.Overdue),
            DueToday = byKind.Sum(k => k.DueToday),
            AssignedToMe = byKind.Sum(k => k.Mine),
            ByKind = byKind.ToDictionary(k => k.Kind, k => k.Open)
        };
    }

    public async Task<TaskDetailResponse?> GetAsync(Guid id, DateOnly today, CancellationToken cancellationToken = default)
    {
        var task = await Tasks()
            .Where(t => t.Id == id)
            .Select(ToResponse(today))
            .FirstOrDefaultAsync(cancellationToken);
        if (task is null) return null;

        var histories = await context.TaskStatusHistories
            .Where(h => h.TaskId == id)
            .OrderBy(h => h.ChangedAt)
            .Select(h => new TaskStatusHistoryResponse
            {
                OldStatus = h.OldStatus,
                NewStatus = h.NewStatus,
                Reason = h.Reason,
                ChangedBy = h.ChangedBy,
                ChangedByName = context.Users.IgnoreQueryFilters()
                    .Where(u => u.Id == h.ChangedBy)
                    .Select(u => u.FullName)
                    .FirstOrDefault(),
                ChangedAt = h.ChangedAt
            })
            .ToListAsync(cancellationToken);

        return new TaskDetailResponse
        {
            Id = task.Id,
            OrganizationId = task.OrganizationId,
            Kind = task.Kind,
            Source = task.Source,
            Title = task.Title,
            Description = task.Description,
            Status = task.Status,
            Priority = task.Priority,
            DueDate = task.DueDate,
            IsOverdue = task.IsOverdue,
            SnoozedUntil = task.SnoozedUntil,
            PropertyId = task.PropertyId,
            PropertyName = task.PropertyName,
            RoomId = task.RoomId,
            RoomNumber = task.RoomNumber,
            Assignee = task.Assignee,
            EntityType = task.EntityType,
            EntityId = task.EntityId,
            Metadata = task.Metadata,
            CreatedAt = task.CreatedAt,
            ClosedAt = task.ClosedAt,
            StatusHistories = histories
        };
    }

    private IQueryable<TaskItem> TasksOf(Guid organizationId, IReadOnlyCollection<string> kinds, Guid? propertyId)
    {
        var tasks = Tasks().Where(t => t.OrganizationId == organizationId && kinds.Contains(t.Kind));
        return propertyId is null ? tasks : tasks.Where(t => t.PropertyId == propertyId);
    }

    // A task of a soft-deleted property, room or assignee still shows their name (same as InvoiceQueries)
    private IQueryable<TaskItem> Tasks() =>
        context.Tasks
            .IgnoreQueryFilters()
            .Where(t => t.DeletedAt == null);

    private static Expression<Func<TaskItem, TaskResponse>> ToResponse(DateOnly today) => t => new TaskResponse
    {
        Id = t.Id,
        OrganizationId = t.OrganizationId,
        Kind = t.Kind,
        Source = t.Source,
        Title = t.Title,
        Description = t.Description,
        Status = t.Status,
        Priority = t.Priority,
        DueDate = t.DueDate,
        IsOverdue = (t.Status == TaskItemStatus.Open || t.Status == TaskItemStatus.InProgress) && t.DueDate < today,
        SnoozedUntil = t.SnoozedUntil,
        PropertyId = t.PropertyId,
        PropertyName = t.Property != null ? t.Property.Name : null,
        RoomId = t.RoomId,
        RoomNumber = t.Room != null ? t.Room.RoomNumber : null,
        Assignee = t.Assignee == null ? null : new TaskAssigneeResponse { Id = t.Assignee.Id, FullName = t.Assignee.FullName },
        EntityType = t.EntityType,
        EntityId = t.EntityId,
        Metadata = t.Metadata,
        CreatedAt = t.CreatedAt,
        ClosedAt = t.ClosedAt
    };
}
