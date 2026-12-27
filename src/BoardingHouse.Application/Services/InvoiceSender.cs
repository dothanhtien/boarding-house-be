using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Services;

// The one way to send an invoice: by hand, in bulk, on creation, as a reminder
public class InvoiceSender(
    IInvoiceRepository invoiceRepository,
    INotificationRecipientQueries recipientQueries,
    IUnitOfWork unitOfWork)
{
    // The caller locks the invoice
    public async Task SendAsync(Invoice invoice, Guid sentBy, CancellationToken cancellationToken) =>
        Send(invoice, await ListRecipientsAsync(invoice.Id, cancellationToken), sentBy);

    // False when the invoice is gone, not due any more once locked, or has no recipient
    public Task<bool> TrySendAsync(
        Guid invoiceId,
        Func<Invoice, CancellationToken, Task<bool>> isDue,
        Guid sentBy,
        CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var invoice = await invoiceRepository.GetAggregateForUpdateAsync(invoiceId, ct);
            if (invoice is null || !await isDue(invoice, ct))
            {
                return false;
            }

            var recipients = await ListRecipientsAsync(invoiceId, ct);
            if (recipients.Count == 0)
            {
                return false;
            }

            Send(invoice, recipients, sentBy);
            return true;
        }, cancellationToken);

    private Task<List<InvoiceRecipientResponse>> ListRecipientsAsync(Guid invoiceId, CancellationToken cancellationToken) =>
        recipientQueries.ListInvoiceRecipientsAsync(invoiceId, DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);

    private static void Send(Invoice invoice, List<InvoiceRecipientResponse> recipients, Guid sentBy)
    {
        // Do not record an email nobody could get
        NotificationChannel[] channels = recipients.Any(r => r.CanReceiveEmail)
            ? [NotificationChannel.InApp, NotificationChannel.Email]
            : [NotificationChannel.InApp];

        invoice.Send(recipients.Select(r => r.UserId).ToList(), channels, sentBy, DateTimeOffset.UtcNow);
    }
}
