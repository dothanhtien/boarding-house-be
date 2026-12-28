using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;

namespace BoardingHouse.Application.Jobs;

/// <summary>
/// Creates the invoice of every lease whose billing day has come (on or before today, UTC) in organizations with
/// <c>AutoGenerateInvoices</c>, through <c>IInvoiceGenerator</c>, and records one generation run per organization and
/// month that had due leases. Safe to re-run: invoiced leases are no longer due, each lease has its own transaction and one
/// organization failing doesn't stop the others.
/// </summary>
public class GenerateDueInvoicesJob(
    IOrganizationSettingsRepository organizationSettingsRepository,
    ILeaseRepository leaseRepository,
    IInvoiceGenerator invoiceGenerator,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<GenerateDueInvoicesJob> logger)
{
    public Task RunAsync(CancellationToken cancellationToken = default) =>
        RunAsync(DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);

    // today is a parameter so integration tests can pick the day of the month
    public async Task RunAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        currentUserAccessor.IsSystemActor = true;

        var organizationIds = await organizationSettingsRepository.ListOrganizationIdsWithAutoGenerateInvoicesAsync(cancellationToken);

        var created = 0;
        var skipped = 0;
        var failed = 0;

        foreach (var organizationId in organizationIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                foreach (var run in await GenerateAsync(organizationId, leaseId: null, today, cancellationToken))
                {
                    created += run.CreatedCount;
                    skipped += run.SkippedCount;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                logger.LogError(ex, "Generate due invoices failed ({OrganizationId})", organizationId);
            }
            finally
            {
                unitOfWork.DiscardChanges();
            }
        }

        logger.LogInformation(
            "Generate due invoices finished: {Organizations} organizations, {Created} created, {Skipped} skipped, {Failed} organizations failed",
            organizationIds.Count, created, skipped, failed);
    }

    public async Task RunForLeaseAsync(Guid organizationId, Guid leaseId, CancellationToken cancellationToken = default)
    {
        currentUserAccessor.IsSystemActor = true;

        var organizationIds = await organizationSettingsRepository.ListOrganizationIdsWithAutoGenerateInvoicesAsync(cancellationToken);
        if (!organizationIds.Contains(organizationId)) return;

        await GenerateAsync(organizationId, leaseId, DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);
    }

    private async Task<List<InvoiceGenerationRun>> GenerateAsync(
        Guid organizationId, Guid? leaseId, DateOnly today, CancellationToken cancellationToken)
    {
        var currentMonth = BillingMonth.Of(today);
        var runs = new List<InvoiceGenerationRun>();

        foreach (var month in new[] { currentMonth.AddMonths(-1), currentMonth })
        {
            var leases = await leaseRepository.ListDueForBillingAsync(organizationId, month, today, leaseId, cancellationToken);
            if (leases.Count == 0) continue;

            runs.Add(await invoiceGenerator.GenerateAllAsync(
                organizationId, propertyId: null, month, today, leases, triggeredBy: null, cancellationToken));
        }

        return runs;
    }
}
