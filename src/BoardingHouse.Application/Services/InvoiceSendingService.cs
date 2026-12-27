using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;

namespace BoardingHouse.Application.Services;

public class InvoiceSendingService(
    IInvoiceRepository invoiceRepository,
    INotificationRecipientQueries recipientQueries,
    IInvoiceQueries invoiceQueries,
    InvoiceSender invoiceSender,
    IUnitOfWork unitOfWork,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<InvoiceSendingService> logger) : IInvoiceSendingService
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<List<InvoiceRecipientResponse>> GetRecipientsAsync(
        Guid invoiceId, CancellationToken cancellationToken = default)
    {
        await EnsureCanReadAsync(invoiceId, cancellationToken);

        return await recipientQueries.ListInvoiceRecipientsAsync(invoiceId, Today, cancellationToken);
    }

    public async Task<List<InvoiceReminderResponse>> GetRemindersAsync(
        Guid invoiceId, CancellationToken cancellationToken = default)
    {
        await EnsureCanReadAsync(invoiceId, cancellationToken);

        return await invoiceQueries.ListRemindersAsync(invoiceId, cancellationToken);
    }

    public async Task<InvoiceDetailResponse> SendAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var invoice = await invoiceRepository.GetAggregateForUpdateAsync(invoiceId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Invoice(invoiceId));

            await organizationScopeAccessor.EnsureScopeAsync(
                invoice.OrganizationId,
                PermissionResources.Invoice,
                PermissionActions.Update,
                NotFoundMessages.Invoice(invoiceId),
                ct);

            await invoiceSender.SendAsync(invoice, currentUserAccessor.RequiredUser.Id, ct);
        }, cancellationToken);

        logger.LogInformation("Invoice sent ({InvoiceId})", invoiceId);

        return await invoiceQueries.GetAsync(invoiceId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Invoice(invoiceId));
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
