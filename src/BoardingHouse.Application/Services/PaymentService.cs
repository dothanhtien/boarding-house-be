using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Payments;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.Services;

public class PaymentService(
    IPaymentRepository paymentRepository,
    IPaymentQueries paymentQueries,
    IInvoiceRepository invoiceRepository,
    ILeaseRepository leaseRepository,
    IDepositReturnRepository depositReturnRepository,
    InvoiceLateFeeResolver lateFeeResolver,
    IUnitOfWork unitOfWork,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentUserAccessor currentUserAccessor,
    ICurrentOrganizationAccessor currentOrganizationAccessor,
    ITaskSynchronizer taskSynchronizer,
    ILogger<PaymentService> logger) : IPaymentService
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<PagedResult<PaymentResponse>> GetAllAsync(PaymentListQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = query.OrganizationId ?? currentOrganizationAccessor.OrganizationId;

        var scope = await organizationScopeAccessor.GetScopeAsync(
            PermissionResources.Payment, PermissionActions.Read, cancellationToken);

        if (organizationId is not null)
        {
            scope.EnsureAllows(organizationId.Value);
        }

        var allowedOrganizationIds = organizationId is null && !scope.IsUnrestricted ? scope.OrganizationIds : null;
        return await paymentQueries.SearchAsync(query, organizationId, allowedOrganizationIds, cancellationToken);
    }

    public async Task<List<PaymentResponse>> GetByInvoiceAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        var organizationId = await invoiceRepository.GetOrganizationIdAsync(invoiceId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Invoice(invoiceId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.Payment,
            PermissionActions.Read,
            NotFoundMessages.Invoice(invoiceId),
            cancellationToken);

        return await paymentQueries.ListByInvoiceAsync(invoiceId, cancellationToken);
    }

    public async Task<PaymentResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var payment = await paymentQueries.GetAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Payment(id));

        await organizationScopeAccessor.EnsureScopeAsync(
            payment.OrganizationId,
            PermissionResources.Payment,
            PermissionActions.Read,
            NotFoundMessages.Payment(id),
            cancellationToken);

        return payment;
    }

    public async Task<PaymentResponse> RecordAsync(Guid invoiceId, RecordPaymentRequest request, CancellationToken cancellationToken = default)
    {
        var (paymentId, organizationId, roomId) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var invoice = await invoiceRepository.GetAggregateForUpdateAsync(invoiceId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Invoice(invoiceId));

            await organizationScopeAccessor.EnsureScopeAsync(
                invoice.OrganizationId,
                PermissionResources.Payment,
                PermissionActions.Create,
                NotFoundMessages.Invoice(invoiceId),
                ct);

            var actorId = currentUserAccessor.RequiredUser.Id;
            var now = DateTimeOffset.UtcNow;
            var lateFee = await lateFeeResolver.ResolveAsync(invoice, ct);
            invoice.RefreshStatus(Today, lateFee, actorId, now);

            if (request.Confirm)
            {
                var confirmScope = await organizationScopeAccessor.GetScopeAsync(
                    PermissionResources.Payment, PermissionActions.Confirm, ct);

                if (!confirmScope.Allows(invoice.OrganizationId))
                {
                    throw new AppForbiddenException("Confirm = true requires the payment:confirm permission");
                }
            }

            var details = new PaymentDetails(
                request.Amount,
                request.Method!.Value,
                request.PaymentDate!.Value,
                await ResolvePayerUserIdAsync(invoice.LeaseId, request, ct),
                request.PayerNameOverride,
                request.TransactionReference,
                request.Note);

            var payment = invoice.RecordPayment(details, actorId, now);
            await paymentRepository.AddAsync(payment, ct);

            if (request.Confirm)
            {
                payment.ConfirmByStaff(actorId, now);
            }

            return (payment.Id, invoice.OrganizationId, await leaseRepository.GetRoomIdAsync(invoice.LeaseId, ct));
        }, cancellationToken);

        logger.LogInformation("Payment recorded ({PaymentId}) for invoice {InvoiceId}", paymentId, invoiceId);
        await SyncTasksAsync(organizationId, roomId);

        return await GetDetailAsync(paymentId, cancellationToken);
    }

    public async Task<PaymentResponse> ConfirmAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var (organizationId, roomId) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var actorId = currentUserAccessor.RequiredUser.Id;
            var now = DateTimeOffset.UtcNow;
            var (payment, invoice) = await LockAsync(id, PermissionActions.Confirm, ct);
            payment.ConfirmByStaff(actorId, now);

            return (invoice.OrganizationId, await leaseRepository.GetRoomIdAsync(invoice.LeaseId, ct));
        }, cancellationToken);

        logger.LogInformation("Payment confirmed ({PaymentId})", id);
        await SyncTasksAsync(organizationId, roomId);

        return await GetDetailAsync(id, cancellationToken);
    }

    public async Task<PaymentResponse> VoidAsync(Guid id, VoidPaymentRequest request, CancellationToken cancellationToken = default)
    {
        var (organizationId, roomId) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var actorId = currentUserAccessor.RequiredUser.Id;
            var now = DateTimeOffset.UtcNow;
            var (payment, invoice) = await LockAsync(id, PermissionActions.Void, ct);

            // A pending payment never counted in the collected deposit, so it can still be discarded
            if (payment.Status == PaymentStatus.Confirmed
                && await depositReturnRepository.ExistsLiveForDepositInvoiceAsync(payment.InvoiceId!.Value, ct))
            {
                throw new AppConflictException(DepositReturn.DepositReturnedMessage);
            }

            payment.VoidByStaff(request.Reason, actorId, now);

            return (invoice.OrganizationId, await leaseRepository.GetRoomIdAsync(invoice.LeaseId, ct));
        }, cancellationToken);

        logger.LogInformation("Payment voided ({PaymentId})", id);
        await SyncTasksAsync(organizationId, roomId);

        return await GetDetailAsync(id, cancellationToken);
    }

    // Locks the invoice before the payment, the order every payment flow takes
    private async Task<(Payment Payment, Invoice Invoice)> LockAsync(
        Guid id, string action, CancellationToken cancellationToken)
    {
        var invoiceId = await paymentRepository.GetInvoiceIdAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Payment(id));

        var invoice = await invoiceRepository.GetAggregateForUpdateAsync(invoiceId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Payment(id));

        await organizationScopeAccessor.EnsureScopeAsync(
            invoice.OrganizationId,
            PermissionResources.Payment,
            action,
            NotFoundMessages.Payment(id),
            cancellationToken);

        var payment = await paymentRepository.GetForUpdateAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Payment(id));

        return (payment, invoice);
    }

    private async Task<Guid?> ResolvePayerUserIdAsync(
        Guid leaseId, RecordPaymentRequest request, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(request.PayerNameOverride))
        {
            return null;
        }

        var tenants = await leaseRepository.ListTenantsAsync(leaseId, cancellationToken);

        if (request.PayerUserId is not { } payerUserId)
        {
            return tenants.FirstOrDefault(t => t.IsRepresentative)?.UserId;
        }

        return tenants.Any(t => t.UserId == payerUserId)
            ? payerUserId
            : throw new AppValidationException(
                "The payment cannot be recorded",
                new Dictionary<string, string[]> { ["payerUserId"] = ["PayerUserId must be a tenant of the lease"] });
    }

    private Task SyncTasksAsync(Guid organizationId, Guid? roomId) =>
        roomId is { } id ? taskSynchronizer.TrySyncRoomAsync(organizationId, id) : Task.CompletedTask;

    private async Task<PaymentResponse> GetDetailAsync(Guid id, CancellationToken cancellationToken) =>
        await paymentQueries.GetAsync(id, cancellationToken) ?? throw new AppNotFoundException(NotFoundMessages.Payment(id));
}
