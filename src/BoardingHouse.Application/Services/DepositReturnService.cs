using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.DepositReturns;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.Services;

public class DepositReturnService(
    IDepositReturnRepository depositReturnRepository,
    IDepositReturnQueries depositReturnQueries,
    ILeaseRepository leaseRepository,
    IInvoiceRepository invoiceRepository,
    IPaymentRepository paymentRepository,
    IUnitOfWork unitOfWork,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentUserAccessor currentUserAccessor,
    ICurrentOrganizationAccessor currentOrganizationAccessor,
    ILogger<DepositReturnService> logger) : IDepositReturnService
{
    public async Task<PagedResult<DepositReturnResponse>> GetAllAsync(
        DepositReturnListQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = query.OrganizationId ?? currentOrganizationAccessor.OrganizationId;

        var scope = await organizationScopeAccessor.GetScopeAsync(
            PermissionResources.DepositReturn, PermissionActions.Read, cancellationToken);

        if (organizationId is not null && !scope.Allows(organizationId.Value))
        {
            throw new AppNotFoundException(NotFoundMessages.Organization(organizationId.Value));
        }

        var allowedOrganizationIds = organizationId is null && !scope.IsUnrestricted ? scope.OrganizationIds : null;
        return await depositReturnQueries.SearchAsync(query, organizationId, allowedOrganizationIds, cancellationToken);
    }

    public async Task<DepositReturnDetailResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var depositReturn = await GetDetailAsync(id, cancellationToken);

        await organizationScopeAccessor.EnsureScopeAsync(
            depositReturn.OrganizationId,
            PermissionResources.DepositReturn,
            PermissionActions.Read,
            NotFoundMessages.DepositReturn(id),
            cancellationToken);

        return depositReturn;
    }

    public async Task<DepositReturnDetailResponse> CreateAsync(
        Guid leaseId, CreateDepositReturnRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            var id = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                // FOR UPDATE, not FOR SHARE: a renewal reads this lease FOR SHARE, so the two cannot pass each other's check
                var lease = await leaseRepository.GetByIdForUpdateAsync(leaseId, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.Lease(leaseId));

                await organizationScopeAccessor.EnsureScopeAsync(
                    lease.OrganizationId,
                    PermissionResources.DepositReturn,
                    PermissionActions.Create,
                    NotFoundMessages.Lease(leaseId),
                    ct);

                var renewalStatus = await leaseRepository.GetRenewalStatusAsync(leaseId, ct);
                var chainIds = await leaseRepository.ListRenewalChainIdsAsync(leaseId, ct);
                var deposit = await invoiceRepository.GetDepositCollectionForShareAsync(chainIds, ct);

                var depositReturn = DepositReturn.Open(
                    lease,
                    renewalStatus,
                    deposit,
                    new DepositReturnDetails(request.DeductionAmount, request.DeductionReason, request.Note),
                    currentUserAccessor.RequiredUser.Id);

                await depositReturnRepository.AddAsync(depositReturn, ct);

                return depositReturn.Id;
            }, cancellationToken);

            logger.LogInformation("Deposit return opened ({DepositReturnId}) for lease {LeaseId}", id, leaseId);

            return await GetDetailAsync(id, cancellationToken);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueIndexNames.DepositReturnLeaseIdLive)
        {
            logger.LogWarning("Open deposit return failed: lease {LeaseId} already has one", leaseId);
            throw new AppConflictException(DepositReturn.AlreadyOpenMessage);
        }
    }

    public async Task<DepositReturnDetailResponse> UpdateAsync(
        Guid id, UpdateDepositReturnRequest request, CancellationToken cancellationToken = default)
    {
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var depositReturn = await LockAsync(id, PermissionActions.Update, ct);
            var current = depositReturn.Details;

            depositReturn.Update(new DepositReturnDetails(
                request.DeductionAmount.OrKeep(current.DeductionAmount),
                request.DeductionReason.OrKeep(current.DeductionReason),
                request.Note.OrKeep(current.Note)));
        }, cancellationToken);

        logger.LogInformation("Deposit return updated ({DepositReturnId})", id);

        return await GetDetailAsync(id, cancellationToken);
    }

    public async Task<DepositReturnDetailResponse> CompleteAsync(
        Guid id, CompleteDepositReturnRequest request, CancellationToken cancellationToken = default)
    {
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var depositReturn = await LockAsync(id, PermissionActions.Complete, ct);

            var payment = depositReturn.Complete(
                request.ReturnedAmount!.Value,
                request.Method,
                request.ReturnedAt!.Value,
                request.TransactionReference,
                currentUserAccessor.RequiredUser.Id,
                DateTimeOffset.UtcNow);

            if (payment is not null)
            {
                await paymentRepository.AddAsync(payment, ct);
            }
        }, cancellationToken);

        logger.LogInformation("Deposit return completed ({DepositReturnId})", id);

        return await GetDetailAsync(id, cancellationToken);
    }

    public async Task<DepositReturnDetailResponse> CancelAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var depositReturn = await LockAsync(id, PermissionActions.Cancel, ct);
            depositReturn.Cancel();
        }, cancellationToken);

        logger.LogInformation("Deposit return cancelled ({DepositReturnId})", id);

        return await GetDetailAsync(id, cancellationToken);
    }

    private async Task<DepositReturn> LockAsync(Guid id, string action, CancellationToken cancellationToken)
    {
        var depositReturn = await depositReturnRepository.GetForUpdateAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.DepositReturn(id));

        await organizationScopeAccessor.EnsureScopeAsync(
            depositReturn.OrganizationId,
            PermissionResources.DepositReturn,
            action,
            NotFoundMessages.DepositReturn(id),
            cancellationToken);

        return depositReturn;
    }

    private async Task<DepositReturnDetailResponse> GetDetailAsync(Guid id, CancellationToken cancellationToken) =>
        await depositReturnQueries.GetAsync(id, cancellationToken)
        ?? throw new AppNotFoundException(NotFoundMessages.DepositReturn(id));
}
