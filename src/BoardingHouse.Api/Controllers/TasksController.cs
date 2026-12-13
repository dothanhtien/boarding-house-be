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
}
