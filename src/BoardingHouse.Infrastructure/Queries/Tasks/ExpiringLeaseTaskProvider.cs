using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.DTOs.Dashboard;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Queries.Tasks;

public class ExpiringLeaseTaskProvider(AppDbContext context) : ITaskProvider
{
    public const int WithinDays = DashboardSummaryQuery.DefaultExpiringWithinDays;

    public string Kind => TaskKinds.ExpiringLease;

    public async Task<IReadOnlyList<TaskSystemDetails>> ListOpenAsync(
        Guid organizationId, DateOnly today, Guid? roomId = null, CancellationToken cancellationToken = default)
    {
        var until = today.AddDays(WithinDays);
        var query = context.Leases.Where(l => l.OrganizationId == organizationId);
        if (roomId is { } id)
        {
            query = query.Where(l => l.RoomId == id);
        }

        var leases = await query
            .Where(l => l.Status == LeaseStatus.Active
                && l.EndDate != null
                && l.EndDate <= until
                && !context.Leases.Any(renewal => renewal.PreviousLeaseId == l.Id))
            .Select(l => new { l.Id, l.LeaseCode, EndDate = l.EndDate!.Value, l.RoomId, l.Room!.RoomNumber, l.Room.PropertyId })
            .ToListAsync(cancellationToken);

        return leases
            .Select(l => new TaskSystemDetails(
                Kind,
                $"{Kind}:{l.Id}:{l.EndDate:yyyy-MM-dd}",
                l.PropertyId,
                l.RoomId,
                $"Lease {l.LeaseCode} of room {l.RoomNumber} ends on {l.EndDate:yyyy-MM-dd}: renew it or plan the move-out",
                TaskPriority.Normal,
                l.EndDate,
                TaskEntityTypes.Lease,
                l.Id,
                new Dictionary<string, string>
                {
                    ["leaseCode"] = l.LeaseCode,
                    ["endDate"] = l.EndDate.ToString("yyyy-MM-dd")
                }))
            .ToList();
    }
}
