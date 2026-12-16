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
                var lease = await leaseRepository.GetByIdForBillingAsync(leaseId, forUpdate: true, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.Lease(leaseId));

                await organizationScopeAccessor.EnsureScopeAsync(
                    lease.OrganizationId,
                    PermissionResources.DepositReturn,
                    PermissionActions.Create,
                    NotFoundMessages.Lease(leaseId),
                    ct);

                var isRenewed = await leaseRepository.ExistsByPreviousLeaseIdAsync(leaseId, cancellationToken: ct);
                var chainIds = await leaseRepository.ListRenewalChainIdsAsync(leaseId, ct);
                var deposit = await invoiceRepository.GetDepositCollectionAsync(chainIds, ct);

                var depositReturn = DepositReturn.Open(
                    lease,
                    isRenewed,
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

    private async Task<DepositReturnDetailResponse> GetDetailAsync(Guid id, CancellationToken cancellationToken) =>
        await depositReturnQueries.GetAsync(id, cancellationToken)
        ?? throw new AppNotFoundException(NotFoundMessages.DepositReturn(id));
}
