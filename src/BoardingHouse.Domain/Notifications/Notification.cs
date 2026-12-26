using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Notifications;

public class Notification : Entity, IAggregateRoot
{
    public const int TitleMaxLength = 255;
    public const int LastErrorMaxLength = 1000;
    public const int MaxAttempts = 5;

    // Must outlast the slowest send, or the mail goes out twice
    public static readonly TimeSpan ClaimDuration = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2)
    ];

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

    public bool HasAttemptsLeft => AttemptCount < MaxAttempts;

    public void Claim(DateTimeOffset now)
    {
        EnsurePending();
        // Counted before the send: one that kills the process must count too, or it is retried forever
        AttemptCount++;
        NextAttemptAt = now + ClaimDuration;
    }

    public void MarkSent(DateTimeOffset now)
    {
        EnsurePending();
        DeliveryStatus = NotificationDeliveryStatus.Delivered;
        SentAt = now;
        NextAttemptAt = null;
        LastError = null;
    }

    public void MarkFailed(string error, DateTimeOffset now)
    {
        EnsurePending();
        if (!HasAttemptsLeft)
        {
            GiveUp(error);
            return;
        }

        LastError = Truncate(error, LastErrorMaxLength);
        NextAttemptAt = now + RetryDelays[Math.Max(AttemptCount, 1) - 1];
    }

    public void Postpone(string error, DateTimeOffset until)
    {
        EnsurePending();
        // Gives back the attempt Claim counted: the provider refused every message, not this one
        AttemptCount = Math.Max(AttemptCount - 1, 0);
        LastError = Truncate(error, LastErrorMaxLength);
        NextAttemptAt = until;
    }

    public void GiveUp(string error)
    {
        EnsurePending();
        DeliveryStatus = NotificationDeliveryStatus.Failed;
        LastError = Truncate(error, LastErrorMaxLength);
        NextAttemptAt = null;
    }

    private void EnsurePending()
    {
        if (DeliveryStatus != NotificationDeliveryStatus.Pending)
        {
            throw new InvalidOperationException($"The notification is already {DeliveryStatus}");
        }
    }

    private static string Truncate(string value, int maxLength)
    {
        if (value.Length <= maxLength)
        {
            return value;
        }

        var length = char.IsHighSurrogate(value[maxLength - 2]) ? maxLength - 2 : maxLength - 1;
        return value[..length] + "…";
    }
}
