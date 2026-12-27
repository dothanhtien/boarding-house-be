using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.Jobs;

// Skips unsent invoices: the owner may still be reviewing them
public class RemindUpcomingInvoicesJob(
    IInvoiceRepository invoiceRepository,
    InvoiceSender invoiceSender,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<RemindUpcomingInvoicesJob> logger)
{
    public Task RunAsync(CancellationToken cancellationToken = default) =>
        RunAsync(DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);

    public async Task RunAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        currentUserAccessor.IsSystemActor = true;

        var invoiceIds = await invoiceRepository.ListIdsToRemindAsync(today, cancellationToken);
        var reminded = 0;
        var failed = 0;

        foreach (var invoiceId in invoiceIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (await invoiceSender.TrySendAsync(
                        invoiceId,
                        (invoice, ct) => invoiceRepository.IsToRemindAsync(invoice.Id, today, ct),
                        SentinelActors.System,
                        cancellationToken))
                {
                    reminded++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                logger.LogError(ex, "Remind invoice failed ({InvoiceId})", invoiceId);
            }
            finally
            {
                unitOfWork.DiscardChanges();
            }
        }

        logger.LogInformation(
            "Remind upcoming invoices finished: {Reminded} reminded, {Skipped} skipped, {Failed} failed",
            reminded, invoiceIds.Count - reminded - failed, failed);
    }
}
