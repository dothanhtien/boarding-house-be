using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.Repositories;

public interface IDepositReturnRepository
{
    Task AddAsync(DepositReturn depositReturn, CancellationToken cancellationToken = default);

    Task<DepositReturn?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken = default);

    Task<bool> ExistsLiveByLeaseIdAsync(Guid leaseId, CancellationToken cancellationToken = default);

    Task<bool> ExistsLiveForDepositInvoiceAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    Task<bool> ExistsUnreturnedDepositByOrganizationIdAsync(Guid organizationId, CancellationToken cancellationToken = default);
}
