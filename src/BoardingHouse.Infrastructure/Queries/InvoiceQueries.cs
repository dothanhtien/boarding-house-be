using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;

namespace BoardingHouse.Infrastructure.Queries;

public class InvoiceQueries(AppDbContext context) : IInvoiceQueries
{
    private static readonly Dictionary<string, Expression<Func<Invoice, object>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = i => i.BillingMonth,
        ["billingMonth"] = i => i.BillingMonth,
        ["dueDate"] = i => i.DueDate,
        ["createdAt"] = i => i.CreatedAt,
        ["invoiceNumber"] = i => i.InvoiceNumber,
        ["totalAmount"] = i => i.TotalAmount
    };

    private static readonly Expression<Func<Invoice, InvoiceResponse>> ToInvoiceResponse = i => new InvoiceResponse
    {
        Id = i.Id,
        OrganizationId = i.OrganizationId,
        PropertyId = i.Lease!.Room!.PropertyId,
        PropertyName = i.Lease.Room.Property!.Name,
        RoomId = i.Lease.RoomId,
        RoomNumber = i.Lease.Room.RoomNumber,
        LeaseId = i.LeaseId,
        LeaseCode = i.Lease.LeaseCode,
        InvoiceNumber = i.InvoiceNumber,
        BillingMonth = i.BillingMonth.FirstDay,
        DueDate = i.DueDate,
        Subtotal = i.Subtotal,
        VatRate = i.VatRate,
        VatAmount = i.VatAmount,
        LateFeeAmount = i.LateFeeAmount,
        DiscountAmount = i.DiscountAmount,
        DiscountReason = i.DiscountReason,
        TotalAmount = i.TotalAmount,
        PaidAmount = i.PaidAmount,
        RemainingAmount = i.TotalAmount - i.PaidAmount,
        Status = i.Status,
        Notes = i.Notes,
        SentAt = i.SentAt,
        CreatedAt = i.CreatedAt,
        UpdatedAt = i.UpdatedAt
    };

    public Task<PagedResult<InvoiceResponse>> SearchAsync(
        InvoiceListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default)
    {
        var invoices = Invoices();

        if (organizationId is not null)
        {
            invoices = invoices.Where(i => i.OrganizationId == organizationId);
        }
        else if (allowedOrganizationIds is not null)
        {
            invoices = invoices.Where(i => allowedOrganizationIds.Contains(i.OrganizationId));
        }

        if (query.PropertyId is not null)
        {
            invoices = invoices.Where(i => i.Lease!.Room!.PropertyId == query.PropertyId);
        }

        if (query.RoomId is not null)
        {
            invoices = invoices.Where(i => i.Lease!.RoomId == query.RoomId);
        }

        if (query.LeaseId is not null)
        {
            invoices = invoices.Where(i => i.LeaseId == query.LeaseId);
        }

        if (query.Status is not null)
        {
            invoices = invoices.Where(i => i.Status == query.Status);
        }

        if (query.AwaitingSend)
        {
            invoices = invoices.Where(InvoiceFilters.AwaitingSend);
        }

        if (query.BillingMonth is { } firstDay)
        {
            var month = BillingMonth.FromFirstDay(firstDay);
            invoices = invoices.Where(i => i.BillingMonth == month);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = LikePattern.Contains(query.Search.Trim());
            invoices = invoices.Where(i =>
                EF.Functions.ILike(i.InvoiceNumber, pattern, LikePattern.EscapeCharacter)
                || EF.Functions.ILike(i.Lease!.LeaseCode, pattern, LikePattern.EscapeCharacter));
        }

        var sortField = SortableFields.GetValueOrDefault(query.SortBy ?? "", SortableFields[""]);

        return invoices.ToPagedResultAsync(
            query, sortField, query.SortOrder, page => page.Select(ToInvoiceResponse), cancellationToken);
    }

    public async Task<InvoiceDetailResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var invoice = await Invoices()
            .Where(i => i.Id == id)
            .Select(ToInvoiceResponse)
            .FirstOrDefaultAsync(cancellationToken);
        if (invoice is null)
        {
            return null;
        }

        var items = await context.InvoiceItems
            .Where(item => item.InvoiceId == id)
            .OrderBy(item => item.SortOrder)
            .Select(item => new InvoiceItemResponse
            {
                Id = item.Id,
                Description = item.Description,
                Quantity = item.Quantity,
                UnitPrice = item.UnitPrice,
                Amount = item.Amount,
                SortOrder = item.SortOrder,
                SourceType = item.SourceType,
                SourceId = item.SourceId
            })
            .ToListAsync(cancellationToken);

        return new InvoiceDetailResponse(invoice) { Items = items };
    }

    public Task<List<InvoiceStatusHistoryResponse>> ListStatusHistoriesAsync(
        Guid invoiceId, CancellationToken cancellationToken = default) =>
        context.InvoiceStatusHistories
            .Where(h => h.InvoiceId == invoiceId)
            .OrderBy(h => h.ChangedAt)
            .ThenBy(h => h.Id)
            .Select(h => new InvoiceStatusHistoryResponse
            {
                Id = h.Id,
                OldStatus = h.OldStatus,
                NewStatus = h.NewStatus,
                Reason = h.Reason,
                ChangedBy = h.ChangedBy,
                ChangedAt = h.ChangedAt
            })
            .ToListAsync(cancellationToken);

    public Task<List<InvoiceReminderResponse>> ListRemindersAsync(
        Guid invoiceId, CancellationToken cancellationToken = default) =>
        context.InvoiceReminders
            .Where(r => r.InvoiceId == invoiceId)
            .OrderByDescending(r => r.CreatedAt)
            .ThenBy(r => r.Id)
            .Select(r => new InvoiceReminderResponse
            {
                Id = r.Id,
                Channel = r.Channel,
                CreatedAt = r.CreatedAt,
                CreatedBy = r.CreatedBy == SentinelActors.System ? null : r.CreatedBy
            })
            .ToListAsync(cancellationToken);

    public async Task<PagedResult<InvoiceGenerationRunResponse>> SearchGenerationRunsAsync(
        InvoiceGenerationRunListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default)
    {
        var runs = context.InvoiceGenerationRuns.AsNoTracking();

        if (organizationId is not null)
        {
            runs = runs.Where(r => r.OrganizationId == organizationId);
        }
        else if (allowedOrganizationIds is not null)
        {
            runs = runs.Where(r => allowedOrganizationIds.Contains(r.OrganizationId));
        }

        if (query.PropertyId is not null)
        {
            runs = runs.Where(r => r.PropertyId == query.PropertyId);
        }

        if (query.BillingMonth is { } firstDay)
        {
            var month = BillingMonth.FromFirstDay(firstDay);
            runs = runs.Where(r => r.BillingMonth == month);
        }

        var paged = await runs.ToPagedResultAsync(query, r => r.StartedAt, SortOrder.Desc, cancellationToken);

        return new PagedResult<InvoiceGenerationRunResponse>
        {
            Items = paged.Items.Select(ToGenerationRunResponse).ToList(),
            Page = paged.Page,
            PageSize = paged.PageSize,
            TotalItems = paged.TotalItems
        };
    }

    public async Task<InvoiceGenerationRunResponse?> GetGenerationRunAsync(
        Guid id, CancellationToken cancellationToken = default) =>
        await context.InvoiceGenerationRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken) is { } run
            ? ToGenerationRunResponse(run)
            : null;

    // A soft-deleted lease, room or property still shows on the invoices it was billed on
    private IQueryable<Invoice> Invoices() =>
        context.Invoices
            .IgnoreQueryFilters()
            .Where(i => i.DeletedAt == null);

    // Loaded as entities: the skipped leases are a jsonb column read through its value converter
    private static InvoiceGenerationRunResponse ToGenerationRunResponse(InvoiceGenerationRun run) => new()
    {
        Id = run.Id,
        OrganizationId = run.OrganizationId,
        PropertyId = run.PropertyId,
        BillingMonth = run.BillingMonth.FirstDay,
        TriggeredBy = run.TriggeredBy,
        StartedAt = run.StartedAt,
        FinishedAt = run.FinishedAt,
        CreatedCount = run.CreatedCount,
        SkippedCount = run.SkippedCount,
        Skipped = run.Skipped
            .Select(skip => new InvoiceGenerationSkipResponse
            {
                LeaseId = skip.LeaseId,
                LeaseCode = skip.LeaseCode,
                RoomNumber = skip.RoomNumber,
                Reasons = skip.Reasons
                    .Select(reason => new InvoiceGenerationSkipReasonResponse { Code = reason.Code, Message = reason.Message })
                    .ToList()
            })
            .ToList()
    };
}
