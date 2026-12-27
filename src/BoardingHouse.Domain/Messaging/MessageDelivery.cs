using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Messaging;

public class MessageDelivery : Entity, IAggregateRoot
{
    public const int RecipientMaxLength = 320;
    public const int SenderMaxLength = 320;
    public const int SubjectMaxLength = 998;
    public const int ProviderMessageIdMaxLength = 255;
    public const int ErrorMaxLength = 1000;

    public Guid? UserId { get; private set; }
    public Guid? NotificationId { get; private set; }
    public MessageChannel Channel { get; private set; }
    public MessageKind Kind { get; private set; }
    public string Recipient { get; private set; } = null!;
    public string? Sender { get; private set; }
    public string? Subject { get; private set; }
    public string Body { get; private set; } = null!;
    public MessageBodyFormat BodyFormat { get; private set; }
    public string? ProviderMessageId { get; private set; }
    public string? RedirectedTo { get; private set; }
    public MessageDeliveryStatus Status { get; private set; }
    public string? Error { get; private set; }
    public DateTimeOffset AttemptedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private MessageDelivery() { }

    public static MessageDelivery Sent(
        MessageEnvelope envelope, string? providerMessageId, DateTimeOffset attemptedAt, DateTimeOffset now) =>
        Create(envelope, MessageDeliveryStatus.Sent, providerMessageId, error: null, attemptedAt, now);

    public static MessageDelivery Failed(
        MessageEnvelope envelope, string error, DateTimeOffset attemptedAt, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return Create(envelope, MessageDeliveryStatus.Failed, providerMessageId: null, error, attemptedAt, now);
    }

    public static MessageDelivery Simulated(MessageEnvelope envelope, DateTimeOffset attemptedAt, DateTimeOffset now) =>
        Create(
            envelope with { RedirectedTo = null },
            MessageDeliveryStatus.Simulated,
            providerMessageId: null,
            error: null,
            attemptedAt,
            now);

    private static MessageDelivery Create(
        MessageEnvelope envelope,
        MessageDeliveryStatus status,
        string? providerMessageId,
        string? error,
        DateTimeOffset attemptedAt,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(envelope.Recipient);
        ArgumentNullException.ThrowIfNull(envelope.Body);

        return new MessageDelivery
        {
            UserId = envelope.UserId,
            NotificationId = envelope.NotificationId,
            Channel = envelope.Channel,
            Kind = envelope.Kind,
            Recipient = Truncate(envelope.Recipient, RecipientMaxLength)!,
            Sender = Truncate(envelope.Sender, SenderMaxLength),
            Subject = Truncate(envelope.Subject, SubjectMaxLength),
            Body = envelope.Body,
            BodyFormat = envelope.BodyFormat,
            ProviderMessageId = Truncate(providerMessageId, ProviderMessageIdMaxLength),
            RedirectedTo = Truncate(envelope.RedirectedTo, RecipientMaxLength),
            Status = status,
            Error = Truncate(error, ErrorMaxLength),
            AttemptedAt = attemptedAt,
            CreatedAt = now
        };
    }

    private static string? Truncate(string? value, int maxLength) =>
        value is not null && value.Length > maxLength ? value[..maxLength] : value;
}
