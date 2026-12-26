using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Repositories;

public class DepositReturnRepository(AppDbContext context) : IDepositReturnRepository
{
    public async Task AddAsync(DepositReturn depositReturn, CancellationToken cancellationToken = default) =>
        await context.DepositReturns.AddAsync(depositReturn, cancellationToken);

    public Task<DepositReturn?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.DepositReturns
            .FromSql($"SELECT * FROM deposit_returns WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> ExistsLiveByLeaseIdAsync(Guid leaseId, CancellationToken cancellationToken = default) =>
        context.DepositReturns
            .AnyAsync(d => d.LeaseId == leaseId && d.Status != DepositReturnStatus.Cancelled, cancellationToken);

    public Task<bool> ExistsPendingByOrganizationIdAsync(Guid organizationId, CancellationToken cancellationToken = default) =>
        context.DepositReturns
            .AnyAsync(d => d.OrganizationId == organizationId && d.Status == DepositReturnStatus.Pending, cancellationToken);

    // The deposit line sits on the first lease of the chain, the return on the last one: walk the renewals forward
    public async Task<bool> ExistsLiveForDepositInvoiceAsync(Guid invoiceId, CancellationToken cancellationToken = default) =>
        await context.Database
            .SqlQuery<bool>($"""
                WITH RECURSIVE chain AS (
                    SELECT source_id AS id FROM invoice_items WHERE invoice_id = {invoiceId} AND source_type = 'DEPOSIT'
                    UNION
                    SELECT l.id FROM leases l JOIN chain c ON l.previous_lease_id = c.id
                )
                SELECT EXISTS (
                    SELECT 1 FROM deposit_returns d JOIN chain c ON d.lease_id = c.id WHERE d.status <> 'CANCELLED'
                ) AS "Value"
                """)
            .SingleAsync(cancellationToken);
}
