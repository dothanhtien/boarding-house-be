using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BoardingHouse.Api.Authorization;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.DTOs.Dashboard;
using BoardingHouse.Application.Services;

namespace BoardingHouse.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
[Authorize]
public class DashboardController(IDashboardService dashboardService) : ControllerBase
{
    [HttpGet("summary")]
    [RequireOrganizationScopedPermission(PermissionResources.Dashboard, PermissionActions.Read)]
    public async Task<ActionResult<ApiResponse<DashboardSummaryResponse>>> GetSummary(
        [FromQuery] DashboardSummaryQuery query, CancellationToken cancellationToken)
    {
        var summary = await dashboardService.GetSummaryAsync(query, cancellationToken);
        return Ok(new ApiResponse<DashboardSummaryResponse> { Data = summary });
    }

    [HttpGet("revenue")]
    [RequireOrganizationScopedPermission(PermissionResources.Dashboard, PermissionActions.Read)]
    public async Task<ActionResult<ApiResponse<List<DashboardMonthlyRevenueResponse>>>> GetRevenue(
        [FromQuery] DashboardRevenueQuery query, CancellationToken cancellationToken)
    {
        var revenue = await dashboardService.GetRevenueAsync(query, cancellationToken);
        return Ok(new ApiResponse<List<DashboardMonthlyRevenueResponse>> { Data = revenue });
    }
}
