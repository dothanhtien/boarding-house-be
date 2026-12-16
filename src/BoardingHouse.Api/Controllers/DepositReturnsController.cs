using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BoardingHouse.Api.Authorization;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.DepositReturns;
using BoardingHouse.Application.Services;

namespace BoardingHouse.Api.Controllers;

[ApiController]
[Authorize]
public class DepositReturnsController(IDepositReturnService depositReturnService) : ControllerBase
{
    [HttpGet("api/deposit-returns")]
    [RequireOrganizationScopedPermission(PermissionResources.DepositReturn, PermissionActions.Read)]
    public async Task<ActionResult<ApiResponse<PagedResult<DepositReturnResponse>>>> GetAll(
        [FromQuery] DepositReturnListQuery query, CancellationToken cancellationToken)
    {
        var depositReturns = await depositReturnService.GetAllAsync(query, cancellationToken);
        return Ok(new ApiResponse<PagedResult<DepositReturnResponse>> { Data = depositReturns });
    }

    [HttpGet("api/deposit-returns/{id:guid}")]
    [RequireOrganizationScopedPermission(PermissionResources.DepositReturn, PermissionActions.Read)]
    public async Task<ActionResult<ApiResponse<DepositReturnDetailResponse>>> GetById(
        Guid id, CancellationToken cancellationToken)
    {
        var depositReturn = await depositReturnService.GetByIdAsync(id, cancellationToken);
        return Ok(new ApiResponse<DepositReturnDetailResponse> { Data = depositReturn });
    }

    [HttpPost("api/leases/{leaseId:guid}/deposit-returns")]
    [RequireOrganizationScopedPermission(PermissionResources.DepositReturn, PermissionActions.Create)]
    public async Task<ActionResult<ApiResponse<DepositReturnDetailResponse>>> Create(
        Guid leaseId, CreateDepositReturnRequest request, CancellationToken cancellationToken)
    {
        var depositReturn = await depositReturnService.CreateAsync(leaseId, request, cancellationToken);
        return CreatedAtAction(
            nameof(GetById),
            new { id = depositReturn.Id },
            new ApiResponse<DepositReturnDetailResponse> { Data = depositReturn });
    }

    [HttpPatch("api/deposit-returns/{id:guid}")]
    [RequireOrganizationScopedPermission(PermissionResources.DepositReturn, PermissionActions.Update)]
    public async Task<ActionResult<ApiResponse<DepositReturnDetailResponse>>> Update(
        Guid id, UpdateDepositReturnRequest request, CancellationToken cancellationToken)
    {
        var depositReturn = await depositReturnService.UpdateAsync(id, request, cancellationToken);
        return Ok(new ApiResponse<DepositReturnDetailResponse> { Data = depositReturn });
    }

    [HttpPost("api/deposit-returns/{id:guid}/complete")]
    [RequireOrganizationScopedPermission(PermissionResources.DepositReturn, PermissionActions.Complete)]
    public async Task<ActionResult<ApiResponse<DepositReturnDetailResponse>>> Complete(
        Guid id, CompleteDepositReturnRequest request, CancellationToken cancellationToken)
    {
        var depositReturn = await depositReturnService.CompleteAsync(id, request, cancellationToken);
        return Ok(new ApiResponse<DepositReturnDetailResponse> { Data = depositReturn });
    }

    [HttpPost("api/deposit-returns/{id:guid}/cancel")]
    [RequireOrganizationScopedPermission(PermissionResources.DepositReturn, PermissionActions.Cancel)]
    public async Task<ActionResult<ApiResponse<DepositReturnDetailResponse>>> Cancel(
        Guid id, CancellationToken cancellationToken)
    {
        var depositReturn = await depositReturnService.CancelAsync(id, cancellationToken);
        return Ok(new ApiResponse<DepositReturnDetailResponse> { Data = depositReturn });
    }
}
