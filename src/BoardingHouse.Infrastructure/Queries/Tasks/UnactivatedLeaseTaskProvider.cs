using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Queries.Tasks;

public class UnactivatedLeaseTaskProvider(AppDbContext context) : ITaskProvider
{
    public string Kind => TaskKinds.UnactivatedLease;

    public async Task<IReadOnlyList<TaskSystemDetails>> ListOpenAsync(
        Guid organizationId, DateOnly today, Guid? roomId = null, CancellationToken cancellationToken = default)
    {
        var query = context.Leases.Where(l => l.OrganizationId == organizationId);
        if (roomId is { } id)
        {
            query = query.Where(l => l.RoomId == id);
        }

        var leases = await query
            .Where(l => l.Status == LeaseStatus.Draft && l.StartDate <= today)
            .Select(l => new { l.Id, l.LeaseCode, l.StartDate, l.RoomId, l.Room!.RoomNumber, l.Room.PropertyId })
            .ToListAsync(cancellationToken);

        return leases
            .Select(l => new TaskSystemDetails(
                Kind,
                $"{Kind}:{l.Id}:{l.StartDate:yyyy-MM-dd}",
                l.PropertyId,
                l.RoomId,
                $"Draft lease {l.LeaseCode} of room {l.RoomNumber} starts on {l.StartDate:yyyy-MM-dd}: activate, reschedule or delete it",
                TaskPriority.High,
                l.StartDate,
                TaskEntityTypes.Lease,
                l.Id,
                new Dictionary<string, string>
                {
                    ["leaseCode"] = l.LeaseCode,
                    ["startDate"] = l.StartDate.ToString("yyyy-MM-dd")
                }))
            .ToList();
    }
}
