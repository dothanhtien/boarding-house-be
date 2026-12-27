using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.Events;

// Keeps Invoice.PaidAmount and status in step with its payments, in the transaction that confirms or voids one
public class InvoicePaymentHandler(
    IInvoiceRepository invoiceRepository,
    IPaymentRepository paymentRepository,
    InvoiceLateFeeResolver lateFeeResolver) : IDomainEventHandler<PaymentConfirmed>, IDomainEventHandler<PaymentVoided>
{
    public async Task HandleAsync(PaymentConfirmed domainEvent, CancellationToken cancellationToken)
    {
        if (domainEvent.InvoiceId is not { } invoiceId)
        {
            return;
        }

        var invoice = await LoadAsync(invoiceId, domainEvent.PaymentId, cancellationToken);
        invoice.ApplyPayment(
            domainEvent.Amount,
            DateOnly.FromDateTime(domainEvent.PaymentDate.UtcDateTime),
            await SumOthersPaidOnTimeAsync(invoice, domainEvent.PaymentId, cancellationToken),
            DateOnly.FromDateTime(domainEvent.ConfirmedAt.UtcDateTime),
            await lateFeeResolver.ResolveAsync(invoice, cancellationToken),
            domainEvent.ConfirmedBy,
            domainEvent.ConfirmedAt,
            domainEvent.PayerUserId);
    }

    public async Task HandleAsync(PaymentVoided domainEvent, CancellationToken cancellationToken)
    {
        if (!domainEvent.WasConfirmed || domainEvent.InvoiceId is not { } invoiceId)
        {
            return;
        }

        var invoice = await LoadAsync(invoiceId, domainEvent.PaymentId, cancellationToken);
        invoice.ReversePayment(
            domainEvent.Amount,
            DateOnly.FromDateTime(domainEvent.PaymentDate.UtcDateTime),
            await SumOthersPaidOnTimeAsync(invoice, domainEvent.PaymentId, cancellationToken),
            DateOnly.FromDateTime(domainEvent.VoidedAt.UtcDateTime),
            await lateFeeResolver.ResolveAsync(invoice, cancellationToken),
            domainEvent.VoidedBy,
            domainEvent.VoidedAt);
    }

    // Without the payment of the event: its new status is not saved yet
    private Task<decimal> SumOthersPaidOnTimeAsync(Invoice invoice, Guid paymentId, CancellationToken cancellationToken) =>
        paymentRepository.SumConfirmedPaidByAsync(invoice.Id, invoice.DueDate, paymentId, cancellationToken);

    // The caller already holds the lock in the usual flows: the query then returns the tracked invoice
    private async Task<Invoice> LoadAsync(Guid invoiceId, Guid paymentId, CancellationToken cancellationToken) =>
        await invoiceRepository.GetAggregateForUpdateAsync(invoiceId, cancellationToken)
            ?? throw new InvalidOperationException($"Invoice '{invoiceId}' of payment '{paymentId}' not found");
}
