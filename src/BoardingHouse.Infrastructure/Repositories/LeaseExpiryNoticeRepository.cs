using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class LeaseExpiryNoticeRepository(AppDbContext context) : ILeaseExpiryNoticeRepository
{
    // Mirrors LeaseExpiryNotice.MilestoneFor: change them together
    public Task<List<Guid>> ListLeaseIdsToNotifyAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        var firstMilestone = today.AddDays(LeaseExpiryNotice.FirstMilestone);
        var lastMilestone = today.AddDays(LeaseExpiryNotice.LastMilestone);

        return context.Leases
            .Where(l => l.Status == LeaseStatus.Active
                && l.EndDate >= today
                && l.EndDate <= firstMilestone
                && l.Organization!.IsActive
                && !context.Leases.Any(renewal => renewal.PreviousLeaseId == l.Id)
                && !context.LeaseExpiryNotices.Any(n => n.LeaseId == l.Id
                    && n.EndDate == l.EndDate
                    && n.DaysBefore == (l.EndDate <= lastMilestone
                        ? LeaseExpiryNotice.LastMilestone
                        : LeaseExpiryNotice.FirstMilestone)))
            .OrderBy(l => l.EndDate)
            .ThenBy(l => l.Id)
            .Select(l => l.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(LeaseExpiryNotice notice, CancellationToken cancellationToken = default) =>
        await context.LeaseExpiryNotices.AddAsync(notice, cancellationToken);
}
