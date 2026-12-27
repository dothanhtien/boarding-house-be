using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Properties;

namespace BoardingHouse.Domain.Tasks;

public class TaskItem : BaseEntity, IAggregateRoot
{
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 2000;
    public const int SourceKeyMaxLength = 200;
    public const int CancelReasonMaxLength = 500;

    public const string TitleRequiredMessage = "Title is required";
    public const string RoomWithoutPropertyMessage = "PropertyId is required when RoomId is set";
    public const string CancelReasonRequiredMessage = "Reason is required";
    public const string ClosedMessage = "The task is already closed";
    public const string SystemFieldsMessage = "Title, description and due date of a system task are set by the system";
    public const string SystemCloseMessage = "A system task closes by itself once the work is done";
    public const string SnoozeInPastMessage = "SnoozedUntil must be after today";
    public static readonly string TitleTooLongMessage = $"Title must be at most {TitleMaxLength} characters";
    public static readonly string DescriptionTooLongMessage = $"Description must be at most {DescriptionMaxLength} characters";
    public static readonly string CancelReasonTooLongMessage = $"Reason must be at most {CancelReasonMaxLength} characters";

    public Guid OrganizationId { get; private set; }
    public Organization? Organization { get; private set; }

    public Guid? PropertyId { get; private set; }
    public Property? Property { get; private set; }

    public Guid? RoomId { get; private set; }
    public Room? Room { get; private set; }

    public string Kind { get; private set; } = null!;
    public TaskSource Source { get; private set; }
    public string? SourceKey { get; private set; }

    public string Title { get; private set; } = null!;
    public string? Description { get; private set; }
    public TaskItemStatus Status { get; private set; } = TaskItemStatus.Open;
    public TaskPriority Priority { get; private set; } = TaskPriority.Normal;
    public DateOnly? DueDate { get; private set; }

    public Guid? AssigneeId { get; private set; }
    public User? Assignee { get; private set; }

    public DateOnly? SnoozedUntil { get; private set; }

    public string? EntityType { get; private set; }
    public Guid? EntityId { get; private set; }
    public IReadOnlyDictionary<string, string> Metadata { get; private set; } = new Dictionary<string, string>();

    public DateTimeOffset? ClosedAt { get; private set; }

    // Null when the system closed the task (RESOLVED)
    public Guid? ClosedBy { get; private set; }

    private readonly List<TaskStatusHistory> _statusHistories = [];

    // Append-only: never loaded, EF inserts what the task adds
    public IReadOnlyCollection<TaskStatusHistory> StatusHistories => _statusHistories;

    public bool IsSnoozed(DateOnly today) => SnoozedUntil > today;

    public bool IsOpen => Status is TaskItemStatus.Open or TaskItemStatus.InProgress;

    private TaskItem() { }

    public static TaskItem CreateManual(
        Guid organizationId,
        Guid? propertyId,
        Guid? roomId,
        string title,
        string? description,
        TaskPriority priority,
        DateOnly? dueDate,
        Guid? assigneeId,
        Guid createdBy,
        DateTimeOffset now)
    {
        if (roomId is not null && propertyId is null)
        {
            throw new DomainException(RoomWithoutPropertyMessage, DomainErrorKind.Validation, nameof(PropertyId));
        }

        var task = new TaskItem
        {
            OrganizationId = organizationId,
            PropertyId = propertyId,
            RoomId = roomId,
            Kind = TaskKinds.Manual,
            Source = TaskSource.Manual,
            Priority = priority,
            DueDate = dueDate,
            AssigneeId = assigneeId,
            CreatedBy = createdBy
        };
        task.SetTitle(title);
        task.SetDescription(description);
        task._statusHistories.Add(new TaskStatusHistory(task.Id, null, TaskItemStatus.Open, null, createdBy, now));
        task.RaiseIfAssigned(previousAssigneeId: null, createdBy);
        return task;
    }

    public static TaskItem CreateSystem(Guid organizationId, TaskSystemDetails details, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(details.Kind) || details.Kind == TaskKinds.Manual)
        {
            throw new InvalidOperationException($"'{details.Kind}' is not a system task kind");
        }

        var task = new TaskItem
        {
            OrganizationId = organizationId,
            Kind = details.Kind,
            Source = TaskSource.System,
            SourceKey = details.SourceKey,
            Priority = details.Priority,
            CreatedBy = SentinelActors.System
        };
        task.Apply(details);
        task._statusHistories.Add(new TaskStatusHistory(task.Id, null, TaskItemStatus.Open, null, null, now));
        return task;
    }

    public void Refresh(TaskSystemDetails details)
    {
        if (Source != TaskSource.System || details.Kind != Kind || details.SourceKey != SourceKey)
        {
            throw new InvalidOperationException($"Task {Id} is not the system task '{details.SourceKey}'");
        }

        EnsureOpen();
        Apply(details);
    }

    public void Update(TaskEdit edit, Guid editedBy, DateOnly today)
    {
        EnsureOpen();

        if (Source == TaskSource.System
            && (edit.Title != Title || edit.Description != Description || edit.DueDate != DueDate))
        {
            throw new DomainException(SystemFieldsMessage);
        }

        if (edit.SnoozedUntil != SnoozedUntil && edit.SnoozedUntil <= today)
        {
            throw new DomainException(SnoozeInPastMessage, DomainErrorKind.Validation, nameof(SnoozedUntil));
        }

        SetTitle(edit.Title);
        SetDescription(edit.Description);
        DueDate = edit.DueDate;
        Priority = edit.Priority;
        var previousAssigneeId = AssigneeId;
        AssigneeId = edit.AssigneeId;
        SnoozedUntil = edit.SnoozedUntil;
        RaiseIfAssigned(previousAssigneeId, editedBy);
    }

    public void Start(Guid changedBy, DateTimeOffset now)
    {
        if (Status != TaskItemStatus.Open)
        {
            throw DomainException.Conflict($"Only an open task can be started (status: {Status})");
        }

        SnoozedUntil = null;
        ChangeStatus(TaskItemStatus.InProgress, null, changedBy, now);
    }

    public void Complete(Guid changedBy, DateTimeOffset now)
    {
        EnsureManual();
        EnsureOpen();
        ChangeStatus(TaskItemStatus.Done, null, changedBy, now);
    }

    public void Cancel(string reason, Guid changedBy, DateTimeOffset now)
    {
        EnsureManual();
        EnsureOpen();

        var trimmed = reason.Trim();
        if (trimmed.Length == 0)
        {
            throw new DomainException(CancelReasonRequiredMessage, DomainErrorKind.Validation, "Reason");
        }

        if (trimmed.Length > CancelReasonMaxLength)
        {
            throw new DomainException(
                CancelReasonTooLongMessage, DomainErrorKind.Validation, "Reason");
        }

        ChangeStatus(TaskItemStatus.Cancelled, trimmed, changedBy, now);
    }

    public void Resolve(DateTimeOffset now)
    {
        if (Source != TaskSource.System)
        {
            throw new InvalidOperationException($"Task {Id} is a manual task: only the system resolves tasks");
        }

        EnsureOpen();
        ChangeStatus(TaskItemStatus.Resolved, null, null, now);
    }

    private void RaiseIfAssigned(Guid? previousAssigneeId, Guid assignedBy)
    {
        if (AssigneeId is { } assigneeId && assigneeId != previousAssigneeId && assigneeId != assignedBy)
        {
            Raise(new TaskAssigned(this, assigneeId));
        }
    }

    private void Apply(TaskSystemDetails details)
    {
        if (details.RoomId is not null && details.PropertyId is null)
        {
            throw new InvalidOperationException(RoomWithoutPropertyMessage);
        }

        PropertyId = details.PropertyId;
        RoomId = details.RoomId;
        SetTitle(details.Title);
        DueDate = details.DueDate;
        EntityType = details.EntityType;
        EntityId = details.EntityId;
        Metadata = new Dictionary<string, string>(details.Metadata);
    }

    private void ChangeStatus(TaskItemStatus next, string? reason, Guid? changedBy, DateTimeOffset now)
    {
        _statusHistories.Add(new TaskStatusHistory(Id, Status, next, reason, changedBy, now));
        Status = next;

        if (!IsOpen)
        {
            ClosedAt = now;
            ClosedBy = changedBy;
            SnoozedUntil = null;
        }
    }

    private void SetTitle(string title)
    {
        var trimmed = title.Trim();
        if (trimmed.Length == 0)
        {
            throw new DomainException(TitleRequiredMessage, DomainErrorKind.Validation, nameof(Title));
        }

        if (trimmed.Length > TitleMaxLength)
        {
            throw new DomainException(
                TitleTooLongMessage, DomainErrorKind.Validation, nameof(Title));
        }

        Title = trimmed;
    }

    private void SetDescription(string? description)
    {
        var trimmed = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (trimmed?.Length > DescriptionMaxLength)
        {
            throw new DomainException(
                DescriptionTooLongMessage, DomainErrorKind.Validation, nameof(Description));
        }

        Description = trimmed;
    }

    private void EnsureOpen()
    {
        if (!IsOpen)
        {
            throw DomainException.Conflict(ClosedMessage);
        }
    }

    private void EnsureManual()
    {
        if (Source == TaskSource.System)
        {
            throw DomainException.Conflict(SystemCloseMessage);
        }
    }
}
