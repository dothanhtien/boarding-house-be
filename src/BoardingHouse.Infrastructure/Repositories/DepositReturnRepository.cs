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

    // Unpaid deposit invoices count too: a payment confirmed at any moment leaves the answer unchanged, so no lock is needed
    public async Task<bool> ExistsUnsettledDepositByOrganizationIdAsync(
        Guid organizationId, CancellationToken cancellationToken = default) =>
        await context.Database
            .SqlQuery<bool>($"""
                WITH RECURSIVE chain AS (
                    SELECT i.source_id AS deposit_lease_id, i.source_id AS lease_id
                    FROM invoices v JOIN invoice_items i ON i.invoice_id = v.id
                    WHERE v.organization_id = {organizationId} AND v.deleted_at IS NULL AND v.status <> 'CANCELLED'
                        AND i.source_type = 'DEPOSIT' AND i.amount > v.discount_amount
                    UNION
                    SELECT c.deposit_lease_id, l.id
                    FROM leases l JOIN chain c ON l.previous_lease_id = c.lease_id
                    WHERE l.deleted_at IS NULL
                )
                SELECT EXISTS (
                    SELECT 1 FROM chain c
                    LEFT JOIN deposit_returns d ON d.lease_id = c.lease_id AND d.status = 'COMPLETED'
                    GROUP BY c.deposit_lease_id
                    HAVING COUNT(d.id) = 0
                ) AS "Value"
                """)
            .SingleAsync(cancellationToken);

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
