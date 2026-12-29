using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Queries;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Infrastructure.Repositories;

public class InvoiceRepository(AppDbContext context) : Repository<Invoice>(context), IInvoiceRepository
{
    public Task<bool> ExistsLiveForLeaseMonthAsync(
        Guid leaseId, BillingMonth billingMonth, CancellationToken cancellationToken = default) =>
        Context.Invoices.AnyAsync(
            i => i.LeaseId == leaseId && i.BillingMonth == billingMonth && i.Status != InvoiceStatus.Cancelled,
            cancellationToken);

    public async Task<List<BilledRent>> ListBilledRentsAsync(
        IReadOnlyCollection<Guid> leaseIds, DateOnly day, CancellationToken cancellationToken = default)
    {
        // A period ends in the month after the one it starts in at the latest
        var since = BillingMonth.Of(day).AddMonths(-1);
        var rents = await InvoiceItemQueries.Live(Context)
            .Where(i => i.SourceType == InvoiceItemSourceType.Rent
                && leaseIds.Contains(i.Invoice!.LeaseId)
                && i.Invoice.BillingMonth >= since)
            .Select(i => new { i.Invoice!.InvoiceNumber, i.Invoice.BillingMonth, i.Invoice.Lease!.StartDate })
            .ToListAsync(cancellationToken);

        return rents.Select(r => new BilledRent(r.InvoiceNumber, BillingPeriod.Of(r.BillingMonth, r.StartDate))).ToList();
    }

    public Task<decimal> SumLiveDepositItemsAsync(
        IReadOnlyCollection<Guid> leaseIds, CancellationToken cancellationToken = default) =>
        InvoiceItemQueries.Live(Context)
            .Where(i => i.SourceType == InvoiceItemSourceType.Deposit && leaseIds.Contains(i.SourceId!.Value))
            .SumAsync(i => i.Amount, cancellationToken);

    // FOR SHARE: voiding a payment locks its invoice FOR UPDATE, so it waits for the deposit return to commit and then
    // sees it (PaymentService.VoidAsync), or the deposit is read after the void
    public async Task<DepositCollection> GetDepositCollectionForShareAsync(
        IReadOnlyCollection<Guid> leaseIds, CancellationToken cancellationToken = default)
    {
        var ids = leaseIds.ToArray();
        await Context.Database
            .SqlQuery<Guid>($"""
                SELECT id AS "Value" FROM invoices
                WHERE id IN (SELECT invoice_id FROM invoice_items WHERE source_type = 'DEPOSIT' AND source_id = ANY({ids}))
                ORDER BY id
                FOR SHARE
                """)
            .ToListAsync(cancellationToken);

        var lines = await InvoiceItemQueries.Live(Context)
            .Where(i => i.SourceType == InvoiceItemSourceType.Deposit && leaseIds.Contains(i.SourceId!.Value))
            .OrderBy(i => i.Invoice!.BillingMonth)
            .Select(i => new { i.Amount, i.Invoice!.Status, i.Invoice.DiscountAmount, i.Invoice.InvoiceNumber })
            .ToListAsync(cancellationToken);

        // An invoice discount is not tied to a line: taking it off the deposit first never refunds more than was paid
        return new DepositCollection(
            lines.Where(l => l.Status == InvoiceStatus.Paid).Sum(l => Math.Max(0, l.Amount - l.DiscountAmount)),
            lines.FirstOrDefault(l => l.Status != InvoiceStatus.Paid)?.InvoiceNumber);
    }

    public async Task<Invoice?> GetAggregateForUpdateAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var invoice = await Context.Invoices
            .FromSql($"SELECT * FROM invoices WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (invoice is null)
        {
            return null;
        }

        await Context.Entry(invoice).Collection(i => i.Items).LoadAsync(cancellationToken);

        return invoice;
    }

    public Task<Guid?> GetOrganizationIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Invoices
            .Where(i => i.Id == id)
            .Select(i => (Guid?)i.OrganizationId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Guid?> GetOrganizationIdIncludingDeletedAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Invoices
            .IgnoreQueryFilters()
            .Where(i => i.Id == id)
            .Select(i => (Guid?)i.OrganizationId)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<(Guid OrganizationId, Guid RoomId)?> GetOrganizationAndRoomIdAsync(
        Guid id, CancellationToken cancellationToken = default)
    {
        var row = await Context.Invoices
            .Where(i => i.Id == id)
            .Select(i => new { i.OrganizationId, i.Lease!.RoomId })
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : (row.OrganizationId, row.RoomId);
    }

    public Task<List<Guid>> ListIdsToMarkOverdueAsync(DateOnly today, CancellationToken cancellationToken = default) =>
        Context.Invoices
            .Where(i => (i.Status == InvoiceStatus.Pending || i.Status == InvoiceStatus.Partial) && i.DueDate < today)
            .OrderBy(i => i.DueDate)
            .ThenBy(i => i.Id)
            .Select(i => i.Id)
            .ToListAsync(cancellationToken);

    public Task<List<Guid>> ListIdsAwaitingSendAsync(
        Guid propertyId, BillingMonth billingMonth, CancellationToken cancellationToken = default) =>
        Context.Invoices
            // A deleted room does not cancel its invoices
            .IgnoreQueryFilters()
            .Where(i => i.DeletedAt == null
                && i.Lease!.Room!.PropertyId == propertyId
                && i.BillingMonth == billingMonth)
            .Where(InvoiceFilters.AwaitingSend)
            .OrderBy(i => i.InvoiceNumber)
            .ThenBy(i => i.Id)
            .Select(i => i.Id)
            .ToListAsync(cancellationToken);

    public Task<List<Guid>> ListIdsToRemindAsync(DateOnly today, CancellationToken cancellationToken = default) =>
        ToRemind(today)
            .OrderBy(i => i.DueDate)
            .ThenBy(i => i.Id)
            .Select(i => i.Id)
            .ToListAsync(cancellationToken);

    public Task<bool> IsToRemindAsync(Guid id, DateOnly today, CancellationToken cancellationToken = default) =>
        ToRemind(today).AnyAsync(i => i.Id == id, cancellationToken);

    private IQueryable<Invoice> ToRemind(DateOnly today) =>
        Context.Invoices
            .Where(i => i.SentAt != null
                && (i.Status == InvoiceStatus.Pending || i.Status == InvoiceStatus.Partial)
                && i.DueDate >= today
                && i.Organization!.IsActive)
            .Join(
                Context.OrganizationSettings.Where(s => s.InvoiceReminderDaysBefore != null),
                invoice => invoice.OrganizationId,
                settings => settings.OrganizationId,
                (invoice, settings) => new
                {
                    Invoice = invoice,
                    WindowStart = invoice.DueDate.AddDays(-settings.InvoiceReminderDaysBefore!.Value)
                })
            .Where(x => x.WindowStart <= today
                && !x.Invoice.Reminders.Any(r => DateOnly.FromDateTime(r.CreatedAt.UtcDateTime) >= x.WindowStart))
            .Select(x => x.Invoice);

    public async Task<int> NextNumberAsync(
        Guid organizationId, BillingMonth billingMonth, CancellationToken cancellationToken = default)
    {
        var firstDay = billingMonth.FirstDay;
        var numbers = await Context.Database
            .SqlQuery<int>($"""
                INSERT INTO invoice_number_sequences (organization_id, billing_month, last_number)
                VALUES ({organizationId}, {firstDay}, 1)
                ON CONFLICT (organization_id, billing_month)
                DO UPDATE SET last_number = invoice_number_sequences.last_number + 1
                RETURNING last_number AS "Value"
                """)
            .ToListAsync(cancellationToken);

        return numbers.Single();
    }

    public Task<string?> FindLiveInvoiceNumberBySourceAsync(
        InvoiceItemSourceType sourceType, Guid sourceId, CancellationToken cancellationToken = default) =>
        InvoiceItemQueries.Live(Context)
            .Where(i => i.SourceType == sourceType && i.SourceId == sourceId)
            .Select(i => i.Invoice!.InvoiceNumber)
            .FirstOrDefaultAsync(cancellationToken);
}
