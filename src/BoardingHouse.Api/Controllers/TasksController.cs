using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BoardingHouse.Api.Authorization;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Tasks;
using BoardingHouse.Application.Services;

namespace BoardingHouse.Api.Controllers;

[ApiController]
[Route("api/tasks")]
[Authorize]
public class TasksController(ITaskService taskService) : ControllerBase
{
    [HttpGet]
    [RequireOrganizationScopedPermission(PermissionResources.Task, PermissionActions.Read)]
    public async Task<ActionResult<ApiResponse<PagedResult<TaskResponse>>>> Search(
        [FromQuery] TaskListQuery query, CancellationToken cancellationToken)
    {
        var tasks = await taskService.SearchAsync(query, cancellationToken);
        return Ok(new ApiResponse<PagedResult<TaskResponse>> { Data = tasks });
    }

    [HttpGet("summary")]
    [RequireOrganizationScopedPermission(PermissionResources.Task, PermissionActions.Read)]
    public async Task<ActionResult<ApiResponse<TaskSummaryResponse>>> GetSummary(
        [FromQuery] TaskSummaryQuery query, CancellationToken cancellationToken)
    {
        var summary = await taskService.GetSummaryAsync(query, cancellationToken);
        return Ok(new ApiResponse<TaskSummaryResponse> { Data = summary });
    }

    [HttpGet("{id:guid}")]
    [RequireOrganizationScopedPermission(PermissionResources.Task, PermissionActions.Read)]
    public async Task<ActionResult<ApiResponse<TaskDetailResponse>>> Get(Guid id, CancellationToken cancellationToken)
    {
        var task = await taskService.GetAsync(id, cancellationToken);
        return Ok(new ApiResponse<TaskDetailResponse> { Data = task });
    }

    [HttpPost]
    [RequireOrganizationScopedPermission(PermissionResources.Task, PermissionActions.Create)]
    public async Task<ActionResult<ApiResponse<TaskDetailResponse>>> Create(
        CreateTaskRequest request, CancellationToken cancellationToken)
    {
        var task = await taskService.CreateAsync(request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, new ApiResponse<TaskDetailResponse> { Data = task });
    }

    [HttpPatch("{id:guid}")]
    [RequireOrganizationScopedPermission(PermissionResources.Task, PermissionActions.Update)]
    public async Task<ActionResult<ApiResponse<TaskDetailResponse>>> Update(
        Guid id, UpdateTaskRequest request, CancellationToken cancellationToken)
    {
        var task = await taskService.UpdateAsync(id, request, cancellationToken);
        return Ok(new ApiResponse<TaskDetailResponse> { Data = task });
    }

    [HttpPost("{id:guid}/start")]
    [RequireOrganizationScopedPermission(PermissionResources.Task, PermissionActions.Update)]
    public async Task<ActionResult<ApiResponse<TaskDetailResponse>>> Start(Guid id, CancellationToken cancellationToken)
    {
        var task = await taskService.StartAsync(id, cancellationToken);
        return Ok(new ApiResponse<TaskDetailResponse> { Data = task });
    }

    [HttpPost("{id:guid}/complete")]
    [RequireOrganizationScopedPermission(PermissionResources.Task, PermissionActions.Update)]
    public async Task<ActionResult<ApiResponse<TaskDetailResponse>>> Complete(Guid id, CancellationToken cancellationToken)
    {
        var task = await taskService.CompleteAsync(id, cancellationToken);
        return Ok(new ApiResponse<TaskDetailResponse> { Data = task });
    }

    [HttpPost("{id:guid}/cancel")]
    [RequireOrganizationScopedPermission(PermissionResources.Task, PermissionActions.Update)]
    public async Task<ActionResult<ApiResponse<TaskDetailResponse>>> Cancel(
        Guid id, CancelTaskRequest request, CancellationToken cancellationToken)
    {
        var task = await taskService.CancelAsync(id, request, cancellationToken);
        return Ok(new ApiResponse<TaskDetailResponse> { Data = task });
    }
}
