using Microsoft.EntityFrameworkCore;
using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Infrastructure.Persistence;

internal static class ClosedLeaseQueries
{
    public static IQueryable<Lease> Since(AppDbContext context, DateOnly since)
    {
        var sinceMoment = new DateTimeOffset(since.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        return context.Leases
            .AsNoTracking()
            .Where(l => (l.Status == LeaseStatus.Expired && l.EndDate >= since)
                || (l.Status == LeaseStatus.Terminated && l.TerminatedAt >= sinceMoment));
    }
}
