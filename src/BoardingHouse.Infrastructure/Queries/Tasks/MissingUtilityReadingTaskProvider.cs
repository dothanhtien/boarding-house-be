using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Queries.Tasks;

/// <summary>
/// One task per lease and month whose invoice <c>InvoiceCalculator.CheckMonthReadings</c> would reject with
/// <c>MissingReading</c>: an ACTIVE lease, a month after its start month and within its stay, no live invoice yet,
/// and a billable metered service without a reading. The SQL mirrors that rule and
/// <c>LeaseUtilityService.IsBillable</c> — change them together.
/// </summary>
public class MissingUtilityReadingTaskProvider(AppDbContext context) : ITaskProvider
{
    // Readings are taken around the billing date: the task shows up this many days before it
    public const int LeadDays = 3;

    public string Kind => TaskKinds.MissingUtilityReading;

    public async Task<IReadOnlyList<TaskSystemDetails>> ListOpenAsync(
        Guid organizationId, DateOnly today, Guid? roomId = null, CancellationToken cancellationToken = default)
    {
        var currentMonth = BillingMonth.Of(today);
        var tasks = new List<TaskSystemDetails>();

        // Next month too: with a billing day of 1–3 its lead window starts in the current month
        foreach (var month in new[] { currentMonth.AddMonths(-1), currentMonth, currentMonth.AddMonths(1) })
        {
            foreach (var lease in await ListLeasesOfMonthAsync(organizationId, month, roomId, cancellationToken))
            {
                if (lease.MissingServices.Count == 0) continue;

                var billingDate = InvoiceCalculator.BillingDateOf(month, InvoiceCalculator.ResolveBillingDay(
                    lease.LeaseBillingDay, lease.PropertyBillingDay, lease.OrganizationBillingDay, lease.StartDate));
                if (billingDate.AddDays(-LeadDays) > today) continue;

                tasks.Add(new TaskSystemDetails(
                    Kind,
                    $"{Kind}:{lease.LeaseId}:{month}",
                    lease.PropertyId,
                    lease.RoomId,
                    $"Record the utility readings of room {lease.RoomNumber} for {month}",
                    TaskPriority.Normal,
                    billingDate,
                    TaskEntityTypes.Room,
                    lease.RoomId,
                    new Dictionary<string, string>
                    {
                        ["readingMonth"] = month.FirstDay.ToString("yyyy-MM-dd"),
                        ["leaseId"] = lease.LeaseId.ToString(),
                        ["leaseCode"] = lease.LeaseCode,
                        ["services"] = string.Join(", ", lease.MissingServices)
                    }));
            }
        }

        return tasks;
    }

    private Task<List<LeaseOfMonth>> ListLeasesOfMonthAsync(
        Guid organizationId, BillingMonth month, Guid? roomId, CancellationToken cancellationToken)
    {
        var firstDay = month.FirstDay;
        var leases = context.Leases.Where(l => l.OrganizationId == organizationId);
        if (roomId is { } id)
        {
            leases = leases.Where(l => l.RoomId == id);
        }

        return leases
            .Where(l => l.Status == LeaseStatus.Active
                && l.StartDate < firstDay
                && (l.EndDate == null || l.EndDate >= firstDay)
                && !context.Invoices.Any(i => i.LeaseId == l.Id
                    && i.BillingMonth == month
                    && i.Status != InvoiceStatus.Cancelled))
            .Select(l => new LeaseOfMonth
            {
                LeaseId = l.Id,
                LeaseCode = l.LeaseCode,
                RoomId = l.RoomId,
                RoomNumber = l.Room!.RoomNumber,
                PropertyId = l.Room.PropertyId,
                StartDate = l.StartDate,
                LeaseBillingDay = l.BillingDay,
                PropertyBillingDay = l.Room.Property!.DefaultBillingDay,
                OrganizationBillingDay = context.OrganizationSettings
                    .Where(s => s.OrganizationId == l.OrganizationId)
                    .Select(s => s.DefaultBillingDay)
                    .FirstOrDefault(),
                // The soft-delete filter on the required Service navigation drops deleted services (IsBillable)
                MissingServices = context.LeaseUtilityServices
                    .Where(s => s.LeaseId == l.Id
                        && s.IsActive
                        && s.Service!.IsActive
                        && s.Service.BillingMethod == UtilityBillingMethod.Metered
                        && !context.UtilityReadings.Any(r => r.RoomId == l.RoomId
                            && r.ServiceId == s.ServiceId
                            && r.ReadingMonth == month))
                    .OrderBy(s => s.Service!.Name)
                    .Select(s => s.Service!.Name)
                    .ToList()
            })
            .ToListAsync(cancellationToken);
    }

    private sealed class LeaseOfMonth
    {
        public required Guid LeaseId { get; init; }
        public required string LeaseCode { get; init; }
        public required Guid RoomId { get; init; }
        public required string RoomNumber { get; init; }
        public required Guid PropertyId { get; init; }
        public required DateOnly StartDate { get; init; }
        public int? LeaseBillingDay { get; init; }
        public int? PropertyBillingDay { get; init; }
        public int? OrganizationBillingDay { get; init; }
        public required List<string> MissingServices { get; init; }
    }
}
