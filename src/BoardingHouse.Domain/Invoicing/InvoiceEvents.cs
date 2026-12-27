using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Domain.Invoicing;

public sealed record InvoiceSent(
    Guid InvoiceId,
    IReadOnlyCollection<Guid> RecipientIds,
    IReadOnlyCollection<NotificationChannel> Channels,
    bool IsFirstTime,
    DateTimeOffset SentAt) : IDomainEvent;
