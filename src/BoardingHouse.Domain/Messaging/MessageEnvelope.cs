namespace BoardingHouse.Domain.Messaging;

/// <summary>What one message carried, whatever came of sending it.</summary>
public sealed record MessageEnvelope(
    MessageChannel Channel,
    MessageKind Kind,
    Guid? UserId,
    string Recipient,
    string? Sender,
    string? Subject,
    string Body,
    MessageBodyFormat BodyFormat,
    string? RedirectedTo = null,
    Guid? NotificationId = null);
