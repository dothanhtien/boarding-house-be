using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class LeaseRepository(AppDbContext context) : Repository<Lease>(context), ILeaseRepository
{
    public Task<Lease?> GetActiveOfMonthByRoomIdAsync(
        Guid roomId, BillingMonth month, CancellationToken cancellationToken = default) =>
        ActiveOfMonth(month).FirstOrDefaultAsync(l => l.RoomId == roomId, cancellationToken);

    private IQueryable<Lease> ActiveOfMonth(BillingMonth month)
    {
        return Context.Leases
            .AsNoTracking()
            .Where(l => l.Status == LeaseStatus.Active
                && l.StartDate <= month.LastDay
                && (l.EndDate == null || l.EndDate >= month.FirstDay));
    }

    public Task<Lease?> GetActiveByRoomIdAsync(Guid roomId, CancellationToken cancellationToken = default) =>
        Context.Leases
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.RoomId == roomId && l.Status == LeaseStatus.Active, cancellationToken);

    public Task<List<Lease>> ListClosedByRoomIdSinceAsync(
        Guid roomId, DateOnly since, CancellationToken cancellationToken = default) =>
        ClosedLeaseQueries.Since(Context, since).Where(l => l.RoomId == roomId).ToListAsync(cancellationToken);

    public async Task<Lease?> GetAggregateForUpdateAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var lease = await Context.Leases
            .FromSql($"SELECT * FROM leases WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (lease is null)
        {
            return null;
        }

        await Context.Entry(lease).Collection(l => l.Tenants).Query()
            .IgnoreQueryFilters()
            .Where(t => t.DeletedAt == null)
            .LoadAsync(cancellationToken);

        await Context.Entry(lease).Collection(l => l.UtilityServices).Query()
            .Include(s => s.Service)
            .LoadAsync(cancellationToken);

        return lease;
    }

    public async Task<Lease?> GetByIdForBillingAsync(Guid id, bool forUpdate, CancellationToken cancellationToken = default)
    {
        if (forUpdate && !await Context.Leases
                .FromSql($"SELECT * FROM leases WHERE id = {id} FOR UPDATE")
                .AnyAsync(cancellationToken))
        {
            return null;
        }

        return await Context.Leases
            .Where(l => l.Id == id)
            .AsNoTracking()
            .Include(l => l.Room!).ThenInclude(r => r.Property)
            .Include(l => l.Tenants)
            .FirstOrDefaultAsync(cancellationToken);
    }

    // Without the utility services: they have no soft delete, so once loaded they would be hard-deleted with the lease
    public async Task<Lease?> GetByIdWithTenantsForDeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var lease = await Context.Leases
            .FromSql($"SELECT * FROM leases WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (lease is null)
        {
            return null;
        }

        await Context.Entry(lease).Collection(l => l.Tenants).LoadAsync(cancellationToken);

        return lease;
    }

    public Task<Lease?> GetByIdForShareAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Leases
            .FromSql($"SELECT * FROM leases WHERE id = {id} FOR SHARE")
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Lease?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Leases
            .FromSql($"SELECT * FROM leases WHERE id = {id} FOR UPDATE")
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Guid?> GetRoomIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Leases
            .Where(l => l.Id == id)
            .Select(l => (Guid?)l.RoomId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Guid?> GetOrganizationIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Leases
            .Where(l => l.Id == id)
            .Select(l => (Guid?)l.OrganizationId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> ExistsActiveByRoomIdAsync(Guid roomId, CancellationToken cancellationToken = default) =>
        Context.Leases.AnyAsync(
            l => l.RoomId == roomId && l.Status == LeaseStatus.Active, cancellationToken);

    public Task<int> CountCurrentTenantsOfActiveLeaseByRoomIdAsync(Guid roomId, CancellationToken cancellationToken = default) =>
        Context.LeaseTenants.CountAsync(
            t => t.Lease!.RoomId == roomId && t.Lease.Status == LeaseStatus.Active && t.LeftDate == null,
            cancellationToken);

    // A soft-deleted room or organization must not hide a lease the user is still on
    public Task<bool> ExistsOpenStayByUserIdAsync(Guid userId, DateOnly today, CancellationToken cancellationToken = default) =>
        Context.LeaseTenants
            .IgnoreQueryFilters()
            .AnyAsync(t => t.UserId == userId
                && t.DeletedAt == null
                && t.Lease!.DeletedAt == null
                && (t.Lease.Status == LeaseStatus.Draft || t.Lease.Status == LeaseStatus.Active)
                && (t.LeftDate == null || t.LeftDate >= today),
                cancellationToken);

    public Task<bool> ExistsOpenByRoomIdAsync(Guid roomId, CancellationToken cancellationToken = default) =>
        Context.Leases.AnyAsync(
            l => l.RoomId == roomId && (l.Status == LeaseStatus.Draft || l.Status == LeaseStatus.Active),
            cancellationToken);

    public Task<List<Guid>> ListIdsToExpireAsync(DateOnly today, CancellationToken cancellationToken = default) =>
        Context.Leases
            .Where(l => l.Status == LeaseStatus.Active && l.EndDate != null && l.EndDate < today)
            .OrderBy(l => l.EndDate)
            .ThenBy(l => l.Id)
            .Select(l => l.Id)
            .ToListAsync(cancellationToken);

    public Task<bool> ExistsByPreviousLeaseIdAsync(
        Guid previousLeaseId, Guid? excludingLeaseId = null, CancellationToken cancellationToken = default) =>
        Context.Leases.AnyAsync(l => l.PreviousLeaseId == previousLeaseId && l.Id != excludingLeaseId, cancellationToken);

    public Task<LeaseStatus?> GetRenewalStatusAsync(Guid leaseId, CancellationToken cancellationToken = default) =>
        Context.Leases
            .Where(l => l.PreviousLeaseId == leaseId)
            .Select(l => (LeaseStatus?)l.Status)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<Guid>> ListRenewalChainIdsAsync(Guid leaseId, CancellationToken cancellationToken = default) =>
        RenewalChainQueries.ListIdsUpToAsync(Context, leaseId, cancellationToken);

    public Task<bool> IsInRenewalChainAsync(Guid leaseId, Guid chainStartId, CancellationToken cancellationToken = default) =>
        Context.Database
            .SqlQuery<bool>($"""
                WITH RECURSIVE chain AS (
                    SELECT id, previous_lease_id FROM leases WHERE id = {chainStartId}
                    UNION
                    SELECT l.id, l.previous_lease_id FROM leases l JOIN chain c ON l.id = c.previous_lease_id
                )
                SELECT EXISTS (SELECT 1 FROM chain WHERE id = {leaseId}) AS "Value"
                """)
            .SingleAsync(cancellationToken);

    public Task<bool> ExistsTenantInOrganizationsAsync(
        Guid userId, IReadOnlySet<Guid> organizationIds, CancellationToken cancellationToken = default) =>
        Context.LeaseTenants
            .IgnoreQueryFilters()
            .AnyAsync(t => t.UserId == userId
                && t.DeletedAt == null
                && t.Lease!.DeletedAt == null
                && organizationIds.Contains(t.Lease.OrganizationId),
                cancellationToken);

    public Task<List<LeaseTenant>> ListTenantsAsync(Guid leaseId, CancellationToken cancellationToken = default) =>
        Context.LeaseTenants
            .AsNoTracking()
            .Where(t => t.LeaseId == leaseId)
            .ToListAsync(cancellationToken);

    public Task<List<LeaseUtilityService>> ListUtilityServicesAsync(Guid leaseId, CancellationToken cancellationToken = default) =>
        Context.LeaseUtilityServices
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(s => s.Service)
            .Where(s => s.LeaseId == leaseId)
            .OrderBy(s => s.Service!.Name)
            .ThenBy(s => s.ServiceId)
            .ToListAsync(cancellationToken);

    public Task<bool> ExistsUtilityServiceUsageAsync(Guid serviceId, CancellationToken cancellationToken = default) =>
        Context.LeaseUtilityServices.AnyAsync(
            s => s.ServiceId == serviceId && s.Lease!.DeletedAt == null,
            cancellationToken);

    public Task<bool> ExistsActiveUtilityServiceInOpenLeaseAsync(Guid serviceId, CancellationToken cancellationToken = default) =>
        Context.LeaseUtilityServices.AnyAsync(
            s => s.ServiceId == serviceId
                && s.IsActive
                && s.Lease!.DeletedAt == null
                && (s.Lease.Status == LeaseStatus.Draft || s.Lease.Status == LeaseStatus.Active),
            cancellationToken);

    public Task<List<Lease>> ListToBillByPropertyAsync(
        Guid propertyId, BillingMonth month, CancellationToken cancellationToken = default) =>
        BillableIn(month)
            .Where(l => l.Room!.PropertyId == propertyId)
            .OrderBy(l => l.Room!.RoomNumber)
            .ThenBy(l => l.StartDate)
            .ThenBy(l => l.Id)
            .ToListAsync(cancellationToken);

    public Task<List<Lease>> ListDueForBillingAsync(
        Guid organizationId, BillingMonth month, DateOnly today, Guid? leaseId = null, CancellationToken cancellationToken = default)
    {
        var currentMonth = BillingMonth.Of(today);
        var daysInCurrentMonth = currentMonth.LastDay.Day;
        var leases = BillableIn(month).Where(l => l.OrganizationId == organizationId && l.StartDate <= today);

        if (leaseId is not null)
        {
            leases = leases.Where(l => l.Id == leaseId);
        }

        // Same rule as BillingPeriod.Of, change them together
        leases = month == currentMonth
            ? leases.Where(l => Math.Min(l.StartDate.Day, daysInCurrentMonth) <= today.Day)
            : leases.Where(l => Math.Min(l.StartDate.Day, daysInCurrentMonth) > today.Day);

        return leases
            .OrderBy(l => l.Room!.Property!.Name)
            .ThenBy(l => l.Room!.RoomNumber)
            .ThenBy(l => l.Id)
            .ToListAsync(cancellationToken);
    }

    private IQueryable<Lease> BillableIn(BillingMonth month)
    {
        var firstDay = month.FirstDay;
        var lastDay = month.LastDay;
        var daysInMonth = lastDay.Day;
        var previousFirstDay = month.AddMonths(-1).FirstDay;
        var previousLastDay = month.AddMonths(-1).LastDay;
        var previousFirstMoment = new DateTimeOffset(previousFirstDay.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var liveUtilityItems = InvoiceItemQueries.Live(Context).Where(i => i.SourceType == InvoiceItemSourceType.Utility);

        return Context.Leases
            .AsNoTracking()
            .Include(l => l.Room)
            // Lease.GetOccupiedPeriod: the stay reaches the first day of the period, firstDay + Min(start day, daysInMonth) - 1
            .Where(l => l.Status != LeaseStatus.Draft
                && !Context.Invoices.Any(i =>
                    i.LeaseId == l.Id && i.BillingMonth == month && i.Status != InvoiceStatus.Cancelled)
                && ((l.StartDate <= lastDay
                        && (l.EndDate == null || l.EndDate >= firstDay.AddDays(Math.Min(l.StartDate.Day, daysInMonth) - 1))
                        // Lease.EndedBeforeStart
                        && (l.Status != LeaseStatus.Terminated
                            || DateOnly.FromDateTime(l.TerminatedAt!.Value.UtcDateTime) >= l.StartDate)
                        && (l.Status != LeaseStatus.Terminated
                            || (l.Tenants.Any(t => t.LeftDate != null)
                                ? l.Tenants.Any(t =>
                                    t.LeftDate >= firstDay.AddDays(Math.Min(l.StartDate.Day, daysInMonth) - 1))
                                : DateOnly.FromDateTime(l.TerminatedAt!.Value.UtcDateTime)
                                    >= firstDay.AddDays(Math.Min(l.StartDate.Day, daysInMonth) - 1))))
                    || ((l.Status == LeaseStatus.Expired || l.Status == LeaseStatus.Terminated)
                        && l.StartDate <= previousLastDay
                        && (l.EndDate == null || l.EndDate >= previousFirstDay)
                        && (l.Status != LeaseStatus.Terminated
                            || (l.Tenants.Any(t => t.LeftDate != null)
                                ? l.Tenants.Any(t => t.LeftDate >= previousFirstDay)
                                : l.TerminatedAt >= previousFirstMoment))
                        && Context.UtilityReadings.Any(r => r.BilledLeaseId == l.Id
                            && (r.Type == UtilityReadingType.MoveOut
                                || (r.Type == UtilityReadingType.Periodic && r.ReadingMonth <= month))
                            && !liveUtilityItems.Any(i => i.SourceId == r.Id)))));
    }
}
