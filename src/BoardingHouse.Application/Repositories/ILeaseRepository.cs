using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Application.Repositories;

public interface ILeaseRepository : IRepository<Lease>
{
    Task<Lease?> GetAggregateForUpdateAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Lease?> GetByIdForBillingAsync(Guid id, bool forUpdate, CancellationToken cancellationToken = default);

    Task<Lease?> GetByIdWithTenantsForDeleteAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Lease?> GetByIdForShareAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Lease?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Lease?> GetActiveOfMonthByRoomIdAsync(
        Guid roomId, BillingMonth month, CancellationToken cancellationToken = default);

    Task<Lease?> GetActiveByRoomIdAsync(Guid roomId, CancellationToken cancellationToken = default);

    Task<List<Lease>> ListClosedByRoomIdSinceAsync(Guid roomId, DateOnly since, CancellationToken cancellationToken = default);

    Task<Guid?> GetRoomIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Guid?> GetOrganizationIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> ExistsActiveByRoomIdAsync(Guid roomId, CancellationToken cancellationToken = default);

    Task<int> CountCurrentTenantsOfActiveLeaseByRoomIdAsync(Guid roomId, CancellationToken cancellationToken = default);

    Task<bool> ExistsOpenStayByUserIdAsync(Guid userId, DateOnly today, CancellationToken cancellationToken = default);

    Task<bool> ExistsOpenByRoomIdAsync(Guid roomId, CancellationToken cancellationToken = default);

    Task<List<Guid>> ListIdsToExpireAsync(DateOnly today, CancellationToken cancellationToken = default);

    Task<List<Lease>> ListToBillByPropertyAsync(
        Guid propertyId, BillingMonth billingMonth, CancellationToken cancellationToken = default);

    // month: the month of today or the one before it, no other
    Task<List<Lease>> ListDueForBillingAsync(
        Guid organizationId, BillingMonth month, DateOnly today, CancellationToken cancellationToken = default);

    Task<bool> ExistsByPreviousLeaseIdAsync(
        Guid previousLeaseId, Guid? excludingLeaseId = null, CancellationToken cancellationToken = default);

    Task<LeaseStatus?> GetRenewalStatusAsync(Guid leaseId, CancellationToken cancellationToken = default);

    Task<List<Guid>> ListRenewalChainIdsAsync(Guid leaseId, CancellationToken cancellationToken = default);

    Task<bool> IsInRenewalChainAsync(Guid leaseId, Guid chainStartId, CancellationToken cancellationToken = default);

    Task<bool> ExistsTenantInOrganizationsAsync(
        Guid userId, IReadOnlySet<Guid> organizationIds, CancellationToken cancellationToken = default);

    Task<List<LeaseTenant>> ListTenantsAsync(Guid leaseId, CancellationToken cancellationToken = default);

    Task<List<LeaseUtilityService>> ListUtilityServicesAsync(Guid leaseId, CancellationToken cancellationToken = default);

    Task<bool> ExistsUtilityServiceUsageAsync(Guid serviceId, CancellationToken cancellationToken = default);

    Task<bool> ExistsActiveUtilityServiceInOpenLeaseAsync(Guid serviceId, CancellationToken cancellationToken = default);
}
