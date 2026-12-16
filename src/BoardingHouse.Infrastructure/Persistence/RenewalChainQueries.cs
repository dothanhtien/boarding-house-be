using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Persistence;

internal static class RenewalChainQueries
{
    // The lease and every lease it renews, back to the first one (which holds the deposit line)
    public static Task<List<Guid>> ListIdsUpToAsync(AppDbContext context, Guid leaseId, CancellationToken cancellationToken) =>
        context.Database
            .SqlQuery<Guid>($"""
                WITH RECURSIVE chain AS (
                    SELECT id, previous_lease_id FROM leases WHERE id = {leaseId}
                    UNION
                    SELECT l.id, l.previous_lease_id FROM leases l JOIN chain c ON l.id = c.previous_lease_id
                )
                SELECT id AS "Value" FROM chain
                """)
            .ToListAsync(cancellationToken);
}
