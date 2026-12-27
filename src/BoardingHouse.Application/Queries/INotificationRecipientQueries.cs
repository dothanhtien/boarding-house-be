using BoardingHouse.Application.DTOs.Invoices;

namespace BoardingHouse.Application.Queries;

// Only returns active users
public interface INotificationRecipientQueries
{
    // Tenants who can open the invoice and still live there; if none, the last to leave
    Task<List<InvoiceRecipientResponse>> ListInvoiceRecipientsAsync(
        Guid invoiceId, DateOnly today, CancellationToken cancellationToken = default);
}
