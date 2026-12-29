using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.Repositories;

public interface IInvoiceRepository : IRepository<Invoice>
{
    Task<bool> ExistsLiveForLeaseMonthAsync(Guid leaseId, BillingMonth billingMonth, CancellationToken cancellationToken = default);

    Task<List<BilledRent>> ListBilledRentsAsync(
        IReadOnlyCollection<Guid> leaseIds, DateOnly day, CancellationToken cancellationToken = default);

    Task<decimal> SumLiveDepositItemsAsync(
        IReadOnlyCollection<Guid> leaseIds, CancellationToken cancellationToken = default);

    Task<DepositCollection> GetDepositCollectionForShareAsync(
        IReadOnlyCollection<Guid> leaseIds, CancellationToken cancellationToken = default);

    Task<Invoice?> GetAggregateForUpdateAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Guid?> GetOrganizationIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Guid?> GetOrganizationIdIncludingDeletedAsync(Guid id, CancellationToken cancellationToken = default);

    Task<(Guid OrganizationId, Guid RoomId)?> GetOrganizationAndRoomIdAsync(
        Guid id, CancellationToken cancellationToken = default);

    Task<List<Guid>> ListIdsToMarkOverdueAsync(DateOnly today, CancellationToken cancellationToken = default);

    Task<List<Guid>> ListIdsAwaitingSendAsync(
        Guid propertyId, BillingMonth billingMonth, CancellationToken cancellationToken = default);

    // One reminder per invoice: skips those already sent since their reminder window opened
    Task<List<Guid>> ListIdsToRemindAsync(DateOnly today, CancellationToken cancellationToken = default);

    Task<bool> IsToRemindAsync(Guid id, DateOnly today, CancellationToken cancellationToken = default);

    Task<int> NextNumberAsync(Guid organizationId, BillingMonth billingMonth, CancellationToken cancellationToken = default);

    Task<string?> FindLiveInvoiceNumberBySourceAsync(
        InvoiceItemSourceType sourceType, Guid sourceId, CancellationToken cancellationToken = default);
}
