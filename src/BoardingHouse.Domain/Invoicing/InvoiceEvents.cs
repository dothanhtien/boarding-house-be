using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Domain.Invoicing;

public sealed record InvoiceSent(
    Guid InvoiceId,
    IReadOnlyCollection<Guid> RecipientIds,
    IReadOnlyCollection<NotificationChannel> Channels,
    bool IsFirstTime,
    DateTimeOffset SentAt) : IDomainEvent;

// Check the status again: a late payment may settle the invoice in the same transaction
public sealed record InvoiceBecameOverdue(Guid InvoiceId) : IDomainEvent;

public sealed record InvoicePaymentApplied(Guid InvoiceId, decimal Amount, Guid? PayerUserId) : IDomainEvent;
