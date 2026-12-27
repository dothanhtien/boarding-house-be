using BoardingHouse.Application.Common;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;

namespace BoardingHouse.Application.Services;

public class InvoiceSendingService(
    IInvoiceRepository invoiceRepository,
    INotificationRecipientQueries recipientQueries,
    IOrganizationScopeAccessor organizationScopeAccessor) : IInvoiceSendingService
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<List<InvoiceRecipientResponse>> GetRecipientsAsync(
        Guid invoiceId, CancellationToken cancellationToken = default)
    {
        await EnsureCanReadAsync(invoiceId, cancellationToken);

        return await recipientQueries.ListInvoiceRecipientsAsync(invoiceId, Today, cancellationToken);
    }

    private async Task EnsureCanReadAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        var organizationId = await invoiceRepository.GetOrganizationIdAsync(invoiceId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Invoice(invoiceId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.Invoice,
            PermissionActions.Read,
            NotFoundMessages.Invoice(invoiceId),
            cancellationToken);
    }
}
