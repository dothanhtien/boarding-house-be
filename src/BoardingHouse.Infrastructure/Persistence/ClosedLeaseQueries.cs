using Microsoft.EntityFrameworkCore;
using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Infrastructure.Persistence;

internal static class ClosedLeaseQueries
{
    public static IQueryable<Lease> Since(AppDbContext context, DateOnly since)
    {
        var sinceMoment = new DateTimeOffset(since.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        // MeterChain.MoveOutDeadline reads LastDayOfStay: without the tenants, a terminated lease falls back to TerminatedAt
        return context.Leases
            .AsNoTracking()
            .Include(l => l.Tenants)
            .Where(l => (l.Status == LeaseStatus.Expired && l.EndDate >= since)
                || (l.Status == LeaseStatus.Terminated && l.TerminatedAt >= sinceMoment));
    }
}
