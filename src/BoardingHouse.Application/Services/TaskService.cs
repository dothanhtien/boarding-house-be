using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Tasks;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Tasks;

namespace BoardingHouse.Application.Services;

public class TaskService(
    ITaskQueries taskQueries,
    IPropertyRepository propertyRepository,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentOrganizationAccessor currentOrganizationAccessor,
    ICurrentUserAccessor currentUserAccessor) : ITaskService
{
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
        var task = await taskQueries.GetAsync(id, Today, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Task(id));

        await EnsureCanAccessAsync(id, task.OrganizationId, task.Kind, PermissionActions.Read, cancellationToken);

        return task;
    }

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
}
