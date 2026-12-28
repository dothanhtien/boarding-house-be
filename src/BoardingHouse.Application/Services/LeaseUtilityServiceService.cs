using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Application.Services;

public class LeaseUtilityServiceService(
    ILeaseRepository leaseRepository,
    ILeaseQueries leaseQueries,
    IUtilityServiceRepository utilityServiceRepository,
    IRoomRepository roomRepository,
    IUnitOfWork unitOfWork,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentUserAccessor currentUserAccessor,
    ITaskSynchronizer taskSynchronizer,
    ILogger<LeaseUtilityServiceService> logger) : ILeaseUtilityServiceService
{
    public async Task<List<LeaseUtilityServiceResponse>> GetAllAsync(Guid leaseId, CancellationToken cancellationToken = default)
    {
        var organizationId = await leaseRepository.GetOrganizationIdAsync(leaseId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Lease(leaseId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.Lease,
            PermissionActions.Read,
            NotFoundMessages.Lease(leaseId),
            cancellationToken);

        return await leaseQueries.ListUtilityServicesAsync(leaseId, cancellationToken);
    }

    public async Task<LeaseUtilityServiceResponse> UpsertAsync(
        Guid leaseId, Guid serviceId, UpsertLeaseUtilityServiceRequest request, CancellationToken cancellationToken = default)
    {
        var (organizationId, roomId) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // FOR UPDATE serializes concurrent upserts of the same (lease, service) pair and status transitions
            var lease = await leaseRepository.GetAggregateForUpdateAsync(leaseId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Lease(leaseId));

            await organizationScopeAccessor.EnsureScopeAsync(
                lease.OrganizationId,
                PermissionResources.Lease,
                PermissionActions.Update,
                NotFoundMessages.Lease(leaseId),
                ct);

            var service = await utilityServiceRepository.GetByIdForShareAsync(serviceId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.UtilityService(serviceId));

            var room = await roomRepository.GetByIdAsync(lease.RoomId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Lease(leaseId));

            lease.UpsertUtilityService(
                service,
                new LeaseUtilityServiceChange
                {
                    UnitPriceOverride = request.UnitPriceOverride.ToChange(),
                    Quantity = request.Quantity.IsSet ? request.Quantity.Value : null,
                    IsActive = request.IsActive.IsSet ? request.IsActive.Value : null
                },
                room,
                currentUserAccessor.RequiredUser.Id);

            return (lease.OrganizationId, lease.RoomId);
        }, cancellationToken);

        logger.LogInformation(
            "Lease utility service upserted (lease {LeaseId}, service {UtilityServiceId})", leaseId, serviceId);
        await taskSynchronizer.TrySyncRoomAsync(organizationId, roomId);

        return await leaseQueries.GetUtilityServiceAsync(leaseId, serviceId, cancellationToken)
            ?? throw new InvalidOperationException($"Utility service '{serviceId}' of lease '{leaseId}' was not saved");
    }

    public async Task RemoveAsync(Guid leaseId, Guid serviceId, CancellationToken cancellationToken = default)
    {
        var (organizationId, roomId) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var lease = await leaseRepository.GetAggregateForUpdateAsync(leaseId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Lease(leaseId));

            await organizationScopeAccessor.EnsureScopeAsync(
                lease.OrganizationId,
                PermissionResources.Lease,
                PermissionActions.Update,
                NotFoundMessages.Lease(leaseId),
                ct);

            lease.RemoveUtilityService(serviceId);

            return (lease.OrganizationId, lease.RoomId);
        }, cancellationToken);

        logger.LogInformation(
            "Lease utility service removed (lease {LeaseId}, service {UtilityServiceId})", leaseId, serviceId);
        await taskSynchronizer.TrySyncRoomAsync(organizationId, roomId);
    }
}
