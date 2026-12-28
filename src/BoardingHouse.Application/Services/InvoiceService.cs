using System.Diagnostics;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.Services;

public class InvoiceService(
    ILeaseRepository leaseRepository,
    IInvoiceRepository invoiceRepository,
    IPaymentRepository paymentRepository,
    IInvoiceQueries invoiceQueries,
    InvoiceLateFeeResolver lateFeeResolver,
    IInvoiceGenerator invoiceGenerator,
    IUnitOfWork unitOfWork,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentUserAccessor currentUserAccessor,
    ICurrentOrganizationAccessor currentOrganizationAccessor,
    ITaskSynchronizer taskSynchronizer,
    ILogger<InvoiceService> logger) : IInvoiceService
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<PagedResult<InvoiceResponse>> GetAllAsync(InvoiceListQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = query.OrganizationId ?? currentOrganizationAccessor.OrganizationId;

        var scope = await organizationScopeAccessor.GetScopeAsync(
            PermissionResources.Invoice, PermissionActions.Read, cancellationToken);

        if (organizationId is not null)
        {
            scope.EnsureAllows(organizationId.Value);
        }

        var allowedOrganizationIds = organizationId is null && !scope.IsUnrestricted ? scope.OrganizationIds : null;

        return await invoiceQueries.SearchAsync(query, organizationId, allowedOrganizationIds, cancellationToken);
    }

    public async Task<InvoiceDetailResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var invoice = await invoiceQueries.GetAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Invoice(id));

        await organizationScopeAccessor.EnsureScopeAsync(
            invoice.OrganizationId,
            PermissionResources.Invoice,
            PermissionActions.Read,
            NotFoundMessages.Invoice(id),
            cancellationToken);

        return invoice;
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

        var roomId = await leaseRepository.GetRoomIdAsync(request.LeaseId, cancellationToken);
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

        await SyncTasksAsync(organizationId, roomId);

        return await GetDetailAsync(invoiceId, cancellationToken);
    }

    public async Task<InvoiceDetailResponse> UpdateAsync(Guid id, UpdateInvoiceRequest request, CancellationToken cancellationToken = default)
    {
        var (organizationId, roomId) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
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

            return (invoice.OrganizationId, await leaseRepository.GetRoomIdAsync(invoice.LeaseId, ct));
        }, cancellationToken);

        logger.LogInformation("Invoice updated ({InvoiceId})", id);
        await SyncTasksAsync(organizationId, roomId);

        return await GetDetailAsync(id, cancellationToken);
    }

    public async Task<InvoiceDetailResponse> CancelAsync(Guid id, CancelInvoiceRequest request, CancellationToken cancellationToken = default)
    {
        var (organizationId, roomId) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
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

            return (invoice.OrganizationId, await leaseRepository.GetRoomIdAsync(invoice.LeaseId, ct));
        }, cancellationToken);

        logger.LogInformation("Invoice cancelled ({InvoiceId})", id);
        await SyncTasksAsync(organizationId, roomId);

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

        return await invoiceQueries.ListStatusHistoriesAsync(id, cancellationToken);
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
            Errors = calculation.Errors.Select(ToIssueResponse).ToList(),
            Warnings = calculation.Warnings.Select(ToIssueResponse).ToList(),
            CanCreate = calculation.CanCreate
        };

    private static InvoiceIssueResponse ToIssueResponse(InvoiceIssue issue) =>
        new() { Code = issue.Code, Message = issue.Message, ServiceId = issue.ServiceId };

    private Task SyncTasksAsync(Guid organizationId, Guid? roomId) =>
        roomId is { } id ? taskSynchronizer.TrySyncRoomAsync(organizationId, id) : Task.CompletedTask;

    private async Task<InvoiceDetailResponse> GetDetailAsync(Guid id, CancellationToken cancellationToken) =>
        await invoiceQueries.GetAsync(id, cancellationToken) ?? throw new AppNotFoundException(NotFoundMessages.Invoice(id));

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
