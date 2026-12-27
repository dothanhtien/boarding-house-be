using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.DTOs.Notifications;

public record NotificationResponse
{
    public required Guid Id { get; init; }
    public Guid? OrganizationId { get; init; }
    public required NotificationAudience Audience { get; init; }
    public required string Title { get; init; }
    public string? Content { get; init; }
    public string? EntityType { get; init; }
    public Guid? EntityId { get; init; }
    public required bool IsRead { get; init; }
    public DateTimeOffset? ReadAt { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
}
