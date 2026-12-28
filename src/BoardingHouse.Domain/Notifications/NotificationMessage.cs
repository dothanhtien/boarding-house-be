namespace BoardingHouse.Domain.Notifications;

public sealed record NotificationMessage(
    NotificationAudience Audience,
    string Title,
    string? Content = null,
    string? EntityType = null,
    Guid? EntityId = null);
