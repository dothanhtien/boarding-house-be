using Mapster;
using System.Diagnostics;
using System.Linq.Expressions;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.Services;

public class InvoiceService(
    ILeaseRepository leaseRepository,
    IInvoiceRepository invoiceRepository,
    IPaymentRepository paymentRepository,
    InvoiceLateFeeResolver lateFeeResolver,
    IInvoiceGenerator invoiceGenerator,
    IUnitOfWork unitOfWork,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentUserAccessor currentUserAccessor,
    ICurrentOrganizationAccessor currentOrganizationAccessor,
    ILogger<InvoiceService> logger) : IInvoiceService
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static readonly Dictionary<string, Expression<Func<Invoice, object>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = i => i.BillingMonth,
        ["billingMonth"] = i => i.BillingMonth,
        ["dueDate"] = i => i.DueDate,
        ["createdAt"] = i => i.CreatedAt,
        ["invoiceNumber"] = i => i.InvoiceNumber,
        ["totalAmount"] = i => i.TotalAmount
    };

    public async Task<PagedResult<InvoiceResponse>> GetAllAsync(InvoiceListQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = query.OrganizationId ?? currentOrganizationAccessor.OrganizationId;

        var scope = await organizationScopeAccessor.GetScopeAsync(
            PermissionResources.Invoice, PermissionActions.Read, cancellationToken);

        if (organizationId is not null && !scope.Allows(organizationId.Value))
        {
            throw new AppNotFoundException(NotFoundMessages.Organization(organizationId.Value));
        }

        var allowedOrganizationIds = organizationId is null && !scope.IsUnrestricted ? scope.OrganizationIds : null;
        var sortField = SortableFields.GetValueOrDefault(query.SortBy ?? "", SortableFields[""]);

        var paged = await invoiceRepository.SearchAsync(
            organizationId,
            allowedOrganizationIds,
            query.PropertyId,
            query.RoomId,
            query.LeaseId,
            query.Status,
            query.BillingMonth is { } month ? BillingMonth.FromFirstDay(month) : null,
            query.Search,
            query,
            sortField,
            query.SortOrder,
            cancellationToken);

        return new PagedResult<InvoiceResponse>
        {
            Items = paged.Items.Adapt<List<InvoiceResponse>>(),
            Page = paged.Page,
            PageSize = paged.PageSize,
            TotalItems = paged.TotalItems
        };
    }

    public async Task<InvoiceDetailResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var invoice = await invoiceRepository.GetByIdWithDetailsAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Invoice(id));

        await organizationScopeAccessor.EnsureScopeAsync(
            invoice.OrganizationId,
            PermissionResources.Invoice,
            PermissionActions.Read,
            NotFoundMessages.Invoice(id),
            cancellationToken);

        return invoice.Adapt<InvoiceDetailResponse>();
    }

    public async Task<InvoicePreviewResponse> PreviewAsync(CreateInvoiceRequest request, CancellationToken cancellationToken = default)
    {
        var lease = await leaseRepository.GetByIdForBillingAsync(request.LeaseId, forUpdate: false, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Lease(request.LeaseId));

        await organizationScopeAccessor.EnsureScopeAsync(
            lease.OrganizationId,
            PermissionResources.Invoice,
            PermissionActions.Create,
            NotFoundMessages.Lease(request.LeaseId),
            cancellationToken);

        var calculation = await invoiceGenerator.CalculateAsync(lease, ToDraft(request), cancellationToken);

        return ToPreviewResponse(lease, request, calculation);
    }

    public async Task<InvoiceDetailResponse> CreateAsync(CreateInvoiceRequest request, CancellationToken cancellationToken = default)
    {
        var organizationId = await leaseRepository.GetOrganizationIdAsync(request.LeaseId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Lease(request.LeaseId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.Invoice,
            PermissionActions.Create,
            NotFoundMessages.Lease(request.LeaseId),
            cancellationToken);

        var draft = ToDraft(request);
        var result = await invoiceGenerator.GenerateAsync(draft, currentUserAccessor.RequiredUser.Id, cancellationToken);

        var invoiceId = result switch
        {
            InvoiceGenerationResult.Created created => created.InvoiceId,
            InvoiceGenerationResult.Skipped { AlreadyInvoiced: true } =>
                throw new AppConflictException($"The lease already has an invoice for {draft.BillingMonth}"),
            InvoiceGenerationResult.Skipped skipped =>
                throw new AppValidationException("The invoice cannot be created", ToErrors(skipped.Errors)),
            _ => throw new UnreachableException()
        };

        return await GetDetailAsync(invoiceId, cancellationToken);
    }

    public async Task<InvoiceDetailResponse> UpdateAsync(Guid id, UpdateInvoiceRequest request, CancellationToken cancellationToken = default)
    {
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var invoice = await invoiceRepository.GetAggregateForUpdateAsync(id, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Invoice(id));

            await organizationScopeAccessor.EnsureScopeAsync(
                invoice.OrganizationId,
                PermissionResources.Invoice,
                PermissionActions.Update,
                NotFoundMessages.Invoice(id),
                ct);

            var current = invoice.Details;
            var details = new InvoiceDetails(
                request.DiscountAmount.OrKeep(current.DiscountAmount),
                request.DiscountReason.OrKeep(current.DiscountReason),
                request.Notes.OrKeep(current.Notes),
                request.DueDate.OrKeep(current.DueDate));

            var customItemChanges = request.CustomItems.IsSet
                ? request.CustomItems.Value!
                    .Select(c => new InvoiceCustomItemChange(c.Id, c.Description, c.Quantity, c.UnitPrice, c.IsDeleted))
                    .ToList()
                : [];

            var now = DateTimeOffset.UtcNow;
            invoice.Update(details, customItemChanges, now);
            invoice.RefreshStatus(
                Today, await lateFeeResolver.ResolveAsync(invoice, ct), currentUserAccessor.RequiredUser.Id, now);
        }, cancellationToken);

        logger.LogInformation("Invoice updated ({InvoiceId})", id);

        return await GetDetailAsync(id, cancellationToken);
    }

    public async Task<InvoiceDetailResponse> CancelAsync(Guid id, CancelInvoiceRequest request, CancellationToken cancellationToken = default)
    {
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var invoice = await invoiceRepository.GetAggregateForUpdateAsync(id, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Invoice(id));

            await organizationScopeAccessor.EnsureScopeAsync(
                invoice.OrganizationId,
                PermissionResources.Invoice,
                PermissionActions.Cancel,
                NotFoundMessages.Invoice(id),
                ct);

            var actorId = currentUserAccessor.RequiredUser.Id;
            var now = DateTimeOffset.UtcNow;
            invoice.Cancel(request.Reason, actorId, now);

            foreach (var payment in await paymentRepository.ListPendingForUpdateByInvoiceIdAsync(id, ct))
            {
                payment.VoidIfPending(Payment.InvoiceCancelledReason, actorId, now);
            }
        }, cancellationToken);

        logger.LogInformation("Invoice cancelled ({InvoiceId})", id);

        return await GetDetailAsync(id, cancellationToken);
    }

    public async Task<List<InvoiceStatusHistoryResponse>> GetStatusHistoriesAsync(
        Guid id, CancellationToken cancellationToken = default)
    {
        var organizationId = await invoiceRepository.GetOrganizationIdAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Invoice(id));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.Invoice,
            PermissionActions.Read,
            NotFoundMessages.Invoice(id),
            cancellationToken);

        var histories = await invoiceRepository.ListStatusHistoriesAsync(id, cancellationToken);

        return histories.Adapt<List<InvoiceStatusHistoryResponse>>();
    }

    private static InvoicePreviewResponse ToPreviewResponse(
        Lease lease, CreateInvoiceRequest request, InvoiceCalculation calculation) => new()
        {
            OrganizationId = lease.OrganizationId,
            PropertyId = lease.Room!.PropertyId,
            PropertyName = lease.Room.Property!.Name,
            RoomId = lease.RoomId,
            RoomNumber = lease.Room.RoomNumber,
            LeaseId = lease.Id,
            LeaseCode = lease.LeaseCode,
            BillingMonth = calculation.BillingMonth.FirstDay,
            DueDate = calculation.DueDate,
            Subtotal = calculation.Totals.Subtotal,
            VatRate = calculation.VatRate,
            VatAmount = calculation.Totals.VatAmount,
            DiscountAmount = calculation.DiscountAmount,
            DiscountReason = calculation.DiscountAmount > 0 ? request.DiscountReason?.Trim() : null,
            TotalAmount = calculation.Totals.TotalAmount,
            Items = calculation.Lines
                .Select((line, index) => new InvoiceLineResponse
                {
                    Description = line.Description,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    Amount = line.Amount,
                    SortOrder = index,
                    SourceType = line.SourceType,
                    SourceId = line.SourceId
                })
                .ToList(),
            Errors = calculation.Errors.Adapt<List<InvoiceIssueResponse>>(),
            Warnings = calculation.Warnings.Adapt<List<InvoiceIssueResponse>>(),
            CanCreate = calculation.CanCreate
        };

    private async Task<InvoiceDetailResponse> GetDetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var invoice = await invoiceRepository.GetByIdWithDetailsAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Invoice(id));

        return invoice.Adapt<InvoiceDetailResponse>();
    }

    private static Dictionary<string, string[]> ToErrors(IEnumerable<InvoiceIssue> issues) =>
        issues
            .GroupBy(i => InvoiceIssueKeys.Of(i.Code))
            .ToDictionary(g => g.Key, g => g.Select(i => i.Message).ToArray());

    private static InvoiceDraft ToDraft(CreateInvoiceRequest request) => new(
        request.LeaseId,
        BillingMonth.FromFirstDay(request.BillingMonth!.Value),
        Today,
        (request.CustomItems ?? [])
            .Select(i => InvoiceLine.Custom(i.Description!, i.Quantity, i.UnitPrice!.Value))
            .ToList(),
        request.DiscountAmount,
        request.DiscountReason,
        request.Notes);
}
