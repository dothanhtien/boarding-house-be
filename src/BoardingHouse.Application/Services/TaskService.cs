using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Tasks;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.Services;

public class TaskService(
    ITaskQueries taskQueries,
    ITaskRepository taskRepository,
    IOrganizationRepository organizationRepository,
    IPropertyRepository propertyRepository,
    IRoomRepository roomRepository,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentOrganizationAccessor currentOrganizationAccessor,
    ICurrentUserAccessor currentUserAccessor,
    IUnitOfWork unitOfWork,
    ILogger<TaskService> logger) : ITaskService
{
    public const string AssigneeNotMemberMessage = "AssigneeId must be a member of the organization";

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<PagedResult<TaskResponse>> SearchAsync(
        TaskListQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = await ResolveReadableOrganizationAsync(query.OrganizationId, query.PropertyId, cancellationToken);
        var kinds = await VisibleKindsAsync(organizationId, cancellationToken);
        if (query.Kind is { } kind)
        {
            kinds = kinds.Where(k => k == kind).ToList();
        }

        return await taskQueries.SearchAsync(
            organizationId, kinds, query, currentUserAccessor.RequiredUser.Id, Today, cancellationToken);
    }

    public async Task<TaskSummaryResponse> GetSummaryAsync(
        TaskSummaryQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = await ResolveReadableOrganizationAsync(query.OrganizationId, query.PropertyId, cancellationToken);
        var kinds = await VisibleKindsAsync(organizationId, cancellationToken);

        return await taskQueries.GetSummaryAsync(
            organizationId, kinds, query.PropertyId, currentUserAccessor.RequiredUser.Id, Today, cancellationToken);
    }

    public async Task<TaskDetailResponse> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var task = await LoadDetailAsync(id, cancellationToken);

        await EnsureCanAccessAsync(id, task.OrganizationId, task.Kind, PermissionActions.Read, cancellationToken);

        return task;
    }

    public async Task<TaskDetailResponse> CreateAsync(
        CreateTaskRequest request, CancellationToken cancellationToken = default)
    {
        var organizationId = ResolveOrganizationId(request.OrganizationId);

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.Task, PermissionActions.Create, cancellationToken: cancellationToken);

        if (request.PropertyId is { } propertyId
            && await propertyRepository.GetOrganizationIdAsync(propertyId, cancellationToken) != organizationId)
        {
            throw new AppNotFoundException(NotFoundMessages.Property(propertyId));
        }

        if (request.RoomId is { } roomId
            && (await roomRepository.GetByIdAsync(roomId, cancellationToken))?.PropertyId != request.PropertyId)
        {
            throw new AppNotFoundException(NotFoundMessages.Room(roomId));
        }

        await EnsureAssigneeAsync(organizationId, request.AssigneeId, cancellationToken);

        var task = TaskItem.CreateManual(
            organizationId,
            request.PropertyId,
            request.RoomId,
            request.Title,
            request.Description,
            request.Priority,
            request.DueDate,
            request.AssigneeId,
            currentUserAccessor.RequiredUser.Id,
            DateTimeOffset.UtcNow);

        await taskRepository.AddAsync(task, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Task created ({TaskId}, organization {OrganizationId})", task.Id, organizationId);

        return await LoadDetailAsync(task.Id, cancellationToken);
    }

    public async Task<TaskDetailResponse> UpdateAsync(
        Guid id, UpdateTaskRequest request, CancellationToken cancellationToken = default)
    {
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var task = await LoadForUpdateAsync(id, ct);

            var assigneeId = request.AssigneeId.OrKeep(task.AssigneeId);
            if (assigneeId != task.AssigneeId)
            {
                await EnsureAssigneeAsync(task.OrganizationId, assigneeId, ct);
            }

            task.Update(
                new TaskEdit(
                    request.Title.OrKeep(task.Title)!,
                    request.Description.OrKeep(task.Description),
                    request.DueDate.OrKeep(task.DueDate),
                    request.Priority.OrKeep(task.Priority) ?? task.Priority,
                    assigneeId,
                    request.SnoozedUntil.OrKeep(task.SnoozedUntil)),
                currentUserAccessor.RequiredUser.Id,
                Today);
        }, cancellationToken);

        logger.LogInformation("Task updated ({TaskId})", id);

        return await LoadDetailAsync(id, cancellationToken);
    }

    public Task<TaskDetailResponse> StartAsync(Guid id, CancellationToken cancellationToken = default) =>
        ChangeStatusAsync(id, (task, userId, now) => task.Start(userId, now), cancellationToken);

    public Task<TaskDetailResponse> CompleteAsync(Guid id, CancellationToken cancellationToken = default) =>
        ChangeStatusAsync(id, (task, userId, now) => task.Complete(userId, now), cancellationToken);

    public Task<TaskDetailResponse> CancelAsync(
        Guid id, CancelTaskRequest request, CancellationToken cancellationToken = default) =>
        ChangeStatusAsync(id, (task, userId, now) => task.Cancel(request.Reason, userId, now), cancellationToken);

    private Guid ResolveOrganizationId(Guid? requestedOrganizationId) =>
        requestedOrganizationId ?? currentOrganizationAccessor.OrganizationId
        ?? throw new AppValidationException("OrganizationId is required — pass it explicitly or set the X-Organization-Id header");

    private async Task<Guid> ResolveReadableOrganizationAsync(
        Guid? requestedOrganizationId, Guid? propertyId, CancellationToken cancellationToken)
    {
        var organizationId = ResolveOrganizationId(requestedOrganizationId);

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.Task, PermissionActions.Read, cancellationToken: cancellationToken);

        if (propertyId is { } id && await propertyRepository.GetOrganizationIdAsync(id, cancellationToken) != organizationId)
        {
            throw new AppNotFoundException(NotFoundMessages.Property(id));
        }

        return organizationId;
    }

    private async Task<List<string>> VisibleKindsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var kinds = new List<string>();
        foreach (var (kind, resource) in TaskKindPermissions.SourceResourceByKind)
        {
            if (resource is null
                || (await organizationScopeAccessor.GetScopeAsync(resource, PermissionActions.Read, cancellationToken))
                .Allows(organizationId))
            {
                kinds.Add(kind);
            }
        }

        return kinds;
    }

    private async Task EnsureCanAccessAsync(
        Guid id, Guid organizationId, string kind, string action, CancellationToken cancellationToken)
    {
        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.Task, action, NotFoundMessages.Task(id), cancellationToken);

        if (!(await VisibleKindsAsync(organizationId, cancellationToken)).Contains(kind))
        {
            throw new AppNotFoundException(NotFoundMessages.Task(id));
        }
    }

    private async Task<TaskDetailResponse> ChangeStatusAsync(
        Guid id, Action<TaskItem, Guid, DateTimeOffset> change, CancellationToken cancellationToken)
    {
        var status = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var task = await LoadForUpdateAsync(id, ct);
            change(task, currentUserAccessor.RequiredUser.Id, DateTimeOffset.UtcNow);
            return task.Status;
        }, cancellationToken);

        logger.LogInformation("Task status changed ({TaskId}, {Status})", id, status);

        return await LoadDetailAsync(id, cancellationToken);
    }

    // After a write, whose own permission was checked: a role with task:create but not task:read must still get the
    // task it just saved, or the client retries and creates it twice
    private async Task<TaskDetailResponse> LoadDetailAsync(Guid id, CancellationToken cancellationToken) =>
        await taskQueries.GetAsync(id, Today, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Task(id));

    // FOR UPDATE: a concurrent sync may refresh or resolve the same task
    private async Task<TaskItem> LoadForUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        var task = await taskRepository.GetForUpdateAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Task(id));

        await EnsureCanAccessAsync(id, task.OrganizationId, task.Kind, PermissionActions.Update, cancellationToken);

        return task;
    }

    private async Task EnsureAssigneeAsync(Guid organizationId, Guid? assigneeId, CancellationToken cancellationToken)
    {
        if (assigneeId is { } userId
            && !await organizationRepository.IsActiveMemberAsync(organizationId, userId, cancellationToken))
        {
            throw new AppValidationException(
                AssigneeNotMemberMessage, new Dictionary<string, string[]> { ["assigneeId"] = [AssigneeNotMemberMessage] });
        }
    }
}
