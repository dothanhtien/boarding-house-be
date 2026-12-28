using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Notifications;
using BoardingHouse.Application.Services;

namespace BoardingHouse.Api.Controllers;

[ApiController]
[Route("api/me/notifications")]
[Authorize]
public class MyNotificationsController(INotificationService notificationService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<NotificationResponse>>>> GetAll(
        [FromQuery] NotificationListQuery query, CancellationToken cancellationToken)
    {
        var notifications = await notificationService.GetMyNotificationsAsync(query, cancellationToken);
        return Ok(new ApiResponse<PagedResult<NotificationResponse>> { Data = notifications });
    }

    [HttpGet("unread-count")]
    public async Task<ActionResult<ApiResponse<UnreadNotificationCountResponse>>> GetUnreadCount(CancellationToken cancellationToken)
    {
        var count = await notificationService.CountMyUnreadAsync(cancellationToken);
        return Ok(new ApiResponse<UnreadNotificationCountResponse> { Data = count });
    }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken cancellationToken)
    {
        await notificationService.MarkReadAsync(id, cancellationToken);
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken cancellationToken)
    {
        await notificationService.MarkAllReadAsync(cancellationToken);
        return NoContent();
    }
}
