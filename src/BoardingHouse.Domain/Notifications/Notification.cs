using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Notifications;

public class Notification : Entity, IAggregateRoot
{
    public const int TitleMaxLength = 255;
    public const int LastErrorMaxLength = 1000;

    public Guid? OrganizationId { get; private set; }
    public Guid UserId { get; private set; }
    public NotificationAudience Audience { get; private set; }
    public string Title { get; private set; } = null!;
    public string? Content { get; private set; }
    public string? EntityType { get; private set; }
    public Guid? EntityId { get; private set; }
    public NotificationChannel Channel { get; private set; }
    public NotificationDeliveryStatus DeliveryStatus { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTimeOffset? NextAttemptAt { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public bool IsRead { get; private set; }
    public DateTimeOffset? ReadAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private Notification() { }

    public static Notification Create(
        Guid userId, NotificationChannel channel, NotificationMessage message, Guid? organizationId, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message.Title);
        if (message.EntityType is null != message.EntityId is null)
        {
            throw new ArgumentException("EntityType and EntityId go together", nameof(message));
        }

        var isDelivered = channel == NotificationChannel.InApp;

        return new Notification
        {
            OrganizationId = organizationId,
            UserId = userId,
            Audience = message.Audience,
            Title = Truncate(message.Title, TitleMaxLength),
            Content = message.Content,
            EntityType = message.EntityType,
            EntityId = message.EntityId,
            Channel = channel,
            DeliveryStatus = isDelivered ? NotificationDeliveryStatus.Delivered : NotificationDeliveryStatus.Pending,
            SentAt = isDelivered ? now : null,
            NextAttemptAt = isDelivered ? null : now,
            CreatedAt = now
        };
    }

    public void MarkRead(DateTimeOffset now)
    {
        if (Channel != NotificationChannel.InApp)
        {
            throw new InvalidOperationException("Only an in-app notification can be read");
        }

        IsRead = true;
        ReadAt ??= now;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length > maxLength ? value[..(maxLength - 1)] + "…" : value;
}
