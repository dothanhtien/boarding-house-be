using BoardingHouse.Application.DTOs.Invoices;

namespace BoardingHouse.Application.Services;

public interface IInvoiceSendingService
{
    Task<List<InvoiceRecipientResponse>> GetRecipientsAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    Task<List<InvoiceReminderResponse>> GetRemindersAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    Task<InvoiceDetailResponse> SendAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    Task<SendInvoicesResponse> SendForPropertyAsync(
        Guid propertyId, SendInvoicesRequest request, CancellationToken cancellationToken = default);
}
