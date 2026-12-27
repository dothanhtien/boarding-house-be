using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.Services;

public class InvoiceSendingService(
    IInvoiceRepository invoiceRepository,
    IPropertyRepository propertyRepository,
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

    public async Task<SendInvoicesResponse> SendForPropertyAsync(
        Guid propertyId, SendInvoicesRequest request, CancellationToken cancellationToken = default)
    {
        var organizationId = await propertyRepository.GetOrganizationIdAsync(propertyId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Property(propertyId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.Invoice,
            PermissionActions.Update,
            NotFoundMessages.Property(propertyId),
            cancellationToken);

        var month = BillingMonth.FromFirstDay(request.BillingMonth!.Value);
        var invoiceIds = await invoiceRepository.ListIdsAwaitingSendAsync(propertyId, month, cancellationToken);
        var sentBy = currentUserAccessor.RequiredUser.Id;
        var sent = 0;
        var failed = 0;

        foreach (var invoiceId in invoiceIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (await invoiceSender.TrySendAsync(
                        invoiceId, (invoice, _) => Task.FromResult(invoice.IsAwaitingSend), sentBy, cancellationToken))
                {
                    sent++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                logger.LogError(ex, "Send invoice failed ({InvoiceId})", invoiceId);
            }
            finally
            {
                unitOfWork.DiscardChanges();
            }
        }

        var result = new SendInvoicesResponse(sent, invoiceIds.Count - sent - failed, failed);
        logger.LogInformation(
            "Invoices sent (property {PropertyId}, month {BillingMonth}): {Sent} sent, {Skipped} skipped, {Failed} failed",
            propertyId, month, result.SentCount, result.SkippedCount, result.FailedCount);

        return result;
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
