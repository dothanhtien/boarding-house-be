using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Payments;

public sealed record PaymentConfirmed(
    Guid PaymentId,
    Guid? InvoiceId,
    decimal Amount,
    DateTimeOffset PaymentDate,
    Guid? ConfirmedBy,
    DateTimeOffset ConfirmedAt,
    Guid? PayerUserId = null) : IDomainEvent;

public sealed record PaymentVoided(
    Guid PaymentId,
    Guid? InvoiceId,
    decimal Amount,
    DateTimeOffset PaymentDate,
    bool WasConfirmed,
    Guid? VoidedBy,
    DateTimeOffset VoidedAt) : IDomainEvent;
