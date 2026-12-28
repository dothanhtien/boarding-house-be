using BoardingHouse.Api.Authorization;
using BoardingHouse.Api.Common;
using BoardingHouse.Api.DTOs.UtilityReadings;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.UtilityReadings;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.MeterReadings;
using BoardingHouse.Application.Services.Storage;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoardingHouse.Api.Controllers;

[ApiController]
[Authorize]
public class UtilityReadingsController(
    IUtilityReadingService utilityReadingService,
    IMeterReadingRecognitionService meterReadingRecognitionService) : ControllerBase
{
    [HttpGet("api/properties/{propertyId:guid}/utility-readings/rooms")]
    [RequireOrganizationScopedPermission(PermissionResources.UtilityReading, PermissionActions.Read)]
    public async Task<ActionResult<ApiResponse<PagedResult<UtilityReadingRoomListItemResponse>>>> GetRooms(
        Guid propertyId, [FromQuery] UtilityReadingRoomListQuery query, CancellationToken cancellationToken)
    {
        var rooms = await utilityReadingService.GetRoomsAsync(propertyId, query, cancellationToken);
        return Ok(new ApiResponse<PagedResult<UtilityReadingRoomListItemResponse>> { Data = rooms });
    }

    [HttpGet("api/rooms/{roomId:guid}/utility-readings/meters")]
    [RequireOrganizationScopedPermission(PermissionResources.UtilityReading, PermissionActions.Read)]
    public async Task<ActionResult<ApiResponse<UtilityReadingRoomMetersResponse>>> GetRoomMeters(
        Guid roomId, [FromQuery] UtilityReadingRoomMetersQuery query, CancellationToken cancellationToken)
    {
        var room = await utilityReadingService.GetRoomMetersAsync(roomId, query, cancellationToken);
        return Ok(new ApiResponse<UtilityReadingRoomMetersResponse> { Data = room });
    }

    [HttpPost("api/rooms/{roomId:guid}/utility-readings")]
    [RequireOrganizationScopedPermission(PermissionResources.UtilityReading, PermissionActions.Create)]
    public async Task<ActionResult<ApiResponse<UtilityReadingRoomMetersResponse>>> Record(
        Guid roomId, RecordRoomUtilityReadingsRequest request, CancellationToken cancellationToken)
    {
        var room = await utilityReadingService.RecordAsync(roomId, request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, new ApiResponse<UtilityReadingRoomMetersResponse> { Data = room });
    }

    [HttpPost("api/rooms/{roomId:guid}/utility-readings/recognize")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MediaLimits.MaxRequestBodyBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MediaLimits.MaxRequestBodyBytes)]
    [RequireOrganizationScopedPermission(PermissionResources.UtilityReading, PermissionActions.Create)]
    public async Task<ActionResult<ApiResponse<RecognizeUtilityReadingResponse>>> Recognize(
        Guid roomId, [FromForm] RecognizeUtilityReadingRequest request, CancellationToken cancellationToken)
    {
        var suggestion = await meterReadingRecognitionService.RecognizeAsync(
            roomId,
            request.ServiceId!.Value,
            request.File!.ToFileUpload(),
            new MeterFrame(request.FrameX!.Value, request.FrameY!.Value, request.FrameWidth!.Value, request.FrameHeight!.Value),
            cancellationToken);
        return Ok(new ApiResponse<RecognizeUtilityReadingResponse> { Data = suggestion });
    }

    [HttpDelete("api/rooms/{roomId:guid}/utility-readings/{readingId:guid}")]
    [RequireOrganizationScopedPermission(PermissionResources.UtilityReading, PermissionActions.Delete)]
    public async Task<IActionResult> Delete(Guid roomId, Guid readingId, CancellationToken cancellationToken)
    {
        await utilityReadingService.DeleteAsync(roomId, readingId, cancellationToken);
        return NoContent();
    }

    [HttpGet("api/leases/{leaseId:guid}/utility-readings")]
    [RequireOrganizationScopedPermission(PermissionResources.UtilityReading, PermissionActions.Read)]
    public async Task<ActionResult<ApiResponse<PagedResult<UtilityReadingResponse>>>> GetByLease(
        Guid leaseId, [FromQuery] LeaseUtilityReadingListQuery query, CancellationToken cancellationToken)
    {
        var readings = await utilityReadingService.GetByLeaseAsync(leaseId, query, cancellationToken);
        return Ok(new ApiResponse<PagedResult<UtilityReadingResponse>> { Data = readings });
    }
}
