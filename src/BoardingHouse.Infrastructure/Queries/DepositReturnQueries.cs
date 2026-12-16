using System.Linq.Expressions;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.DepositReturns;
using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Queries;

public class DepositReturnQueries(AppDbContext context) : IDepositReturnQueries
{
    private static readonly Dictionary<string, Expression<Func<DepositReturn, object>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = d => d.CreatedAt,
        ["createdAt"] = d => d.CreatedAt,
        ["returnedAt"] = d => d.ReturnedAt!,
        ["depositOriginal"] = d => d.DepositOriginal
    };

    public Task<PagedResult<DepositReturnResponse>> SearchAsync(
        DepositReturnListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default)
    {
        var depositReturns = DepositReturns();

        if (organizationId is not null)
        {
            depositReturns = depositReturns.Where(d => d.OrganizationId == organizationId);
        }
        else if (allowedOrganizationIds is not null)
        {
            depositReturns = depositReturns.Where(d => allowedOrganizationIds.Contains(d.OrganizationId));
        }

        if (query.PropertyId is not null)
        {
            depositReturns = depositReturns.Where(d => d.Lease!.Room!.PropertyId == query.PropertyId);
        }

        if (query.LeaseId is not null)
        {
            depositReturns = depositReturns.Where(d => d.LeaseId == query.LeaseId);
        }

        if (query.Status is not null)
        {
            depositReturns = depositReturns.Where(d => d.Status == query.Status);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = LikePattern.Contains(query.Search.Trim());
            depositReturns = depositReturns.Where(d =>
                EF.Functions.ILike(d.Lease!.LeaseCode, pattern, LikePattern.EscapeCharacter)
                || EF.Functions.ILike(d.Lease.Room!.RoomNumber, pattern, LikePattern.EscapeCharacter));
        }

        var sortField = SortableFields.GetValueOrDefault(query.SortBy ?? "", SortableFields[""]);

        return depositReturns.ToPagedResultAsync(
            query, sortField, query.SortOrder, Project, cancellationToken);
    }

    public async Task<DepositReturnDetailResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var depositReturn = await Project(DepositReturns().Where(d => d.Id == id))
            .FirstOrDefaultAsync(cancellationToken);

        if (depositReturn is null)
        {
            return null;
        }

        if (depositReturn.Status != DepositReturnStatus.Pending)
        {
            return new DepositReturnDetailResponse(depositReturn);
        }

        var chainIds = await RenewalChainQueries.ListIdsUpToAsync(context, depositReturn.LeaseId, cancellationToken);

        var unpaidInvoices = await context.Invoices
            .AsNoTracking()
            .Where(i => chainIds.Contains(i.LeaseId)
                && (i.Status == InvoiceStatus.Pending || i.Status == InvoiceStatus.Partial || i.Status == InvoiceStatus.Overdue))
            .OrderBy(i => i.BillingMonth)
            .Select(i => new DepositReturnUnpaidInvoiceResponse
            {
                Id = i.Id,
                InvoiceNumber = i.InvoiceNumber,
                BillingMonth = i.BillingMonth.FirstDay,
                RemainingAmount = i.TotalAmount - i.PaidAmount
            })
            .ToListAsync(cancellationToken);

        var liveUtilityItems = InvoiceItemQueries.Live(context)
            .Where(i => i.SourceType == InvoiceItemSourceType.Utility);

        var uninvoicedReadingCount = await context.UtilityReadings
            .CountAsync(r => r.BilledLeaseId != null
                && chainIds.Contains(r.BilledLeaseId.Value)
                && !liveUtilityItems.Any(i => i.SourceId == r.Id), cancellationToken);

        return new DepositReturnDetailResponse(depositReturn)
        {
            UnpaidInvoices = unpaidInvoices,
            SuggestedDeduction = Math.Min(unpaidInvoices.Sum(i => i.RemainingAmount), depositReturn.DepositOriginal),
            UninvoicedReadingCount = uninvoicedReadingCount
        };
    }

    // A return stays visible after its room or property is deleted: deleting a room only needs its leases to be closed,
    // which is when a deposit is returned
    private IQueryable<DepositReturn> DepositReturns() => context.DepositReturns.IgnoreQueryFilters().AsNoTracking();

    // At most one payment per deposit return: it is created confirmed on completion and /api/payments cannot void it
    private IQueryable<DepositReturnResponse> Project(IQueryable<DepositReturn> depositReturns) =>
        depositReturns.LeftJoin(
            context.Payments,
            d => (Guid?)d.Id,
            p => p.DepositReturnId,
            (d, p) => new DepositReturnResponse
            {
                Id = d.Id,
                OrganizationId = d.OrganizationId,
                PropertyId = d.Lease!.Room!.PropertyId,
                PropertyName = d.Lease.Room.Property!.Name,
                RoomId = d.Lease.RoomId,
                RoomNumber = d.Lease.Room.RoomNumber,
                LeaseId = d.LeaseId,
                LeaseCode = d.Lease.LeaseCode,
                Status = d.Status,
                DepositOriginal = d.DepositOriginal,
                DeductionAmount = d.DeductionAmount,
                DeductionReason = d.DeductionReason,
                ReturnedAmount = d.ReturnedAmount,
                ReturnedAt = d.ReturnedAt,
                ProcessedBy = d.ProcessedBy,
                PaymentId = p == null ? null : p.Id,
                PaymentMethod = p == null ? null : p.Method,
                TransactionReference = p == null ? null : p.TransactionReference,
                Note = d.Note,
                CreatedBy = d.CreatedBy,
                CreatedAt = d.CreatedAt,
                UpdatedAt = d.UpdatedAt
            });
}
