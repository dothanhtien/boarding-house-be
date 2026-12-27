using BoardingHouse.Application.Common.Listing;

namespace BoardingHouse.Application.DTOs.Notifications;

public record NotificationListQuery : PageRequest
{
    public bool UnreadOnly { get; init; }
}
