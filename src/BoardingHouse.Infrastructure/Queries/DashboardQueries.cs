using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.DTOs.Dashboard;
using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Queries;

public class DashboardQueries(AppDbContext context) : IDashboardQueries
{
    private const int ExpiringLeaseLimit = 10;

    public async Task<DashboardSummaryResponse> GetSummaryAsync(
        Guid organizationId,
        Guid? propertyId,
        BillingMonth month,
        DateOnly today,
        int expiringWithinDays,
        CancellationToken cancellationToken = default)
    {
        var rooms = await RoomsOf(organizationId, propertyId)
            .GroupBy(r => r.RoomStatus)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, cancellationToken);

        var leases = LeasesOf(organizationId, propertyId);
        var leaseCounts = await leases
            .GroupBy(l => l.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, cancellationToken);

        var expiringUntil = today.AddDays(expiringWithinDays);
        var expiring = leases.Where(l => l.Status == LeaseStatus.Active && l.EndDate != null && l.EndDate <= expiringUntil);
        var expiringCount = await expiring.CountAsync(cancellationToken);
        var expiringLeases = await expiring
            .OrderBy(l => l.EndDate)
            .ThenBy(l => l.LeaseCode)
            .Take(ExpiringLeaseLimit)
            .Select(l => new DashboardExpiringLeaseResponse
            {
                Id = l.Id,
                LeaseCode = l.LeaseCode,
                PropertyId = l.Room!.PropertyId,
                PropertyName = l.Room.Property!.Name,
                RoomId = l.RoomId,
                RoomNumber = l.Room.RoomNumber,
                EndDate = l.EndDate!.Value,
                RepresentativeName = l.Tenants
                    .Where(t => t.IsRepresentative)
                    .Select(t => t.User!.FullName)
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        var invoices = InvoicesOf(organizationId, propertyId);
        var billing = await invoices
            .Where(i => i.BillingMonth == month)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Count = g.Count(),
                PaidCount = g.Count(i => i.Status == InvoiceStatus.Paid),
                Invoiced = g.Sum(i => i.TotalAmount),
                Paid = g.Sum(i => i.PaidAmount)
            })
            .FirstOrDefaultAsync(cancellationToken);

        var receivables = await invoices
            .Where(i => i.Status != InvoiceStatus.Paid)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Count = g.Count(),
                Outstanding = g.Sum(i => i.TotalAmount - i.PaidAmount),
                OverdueCount = g.Count(i => i.Status == InvoiceStatus.Overdue),
                Overdue = g.Sum(i => i.Status == InvoiceStatus.Overdue ? i.TotalAmount - i.PaidAmount : 0m)
            })
            .FirstOrDefaultAsync(cancellationToken);

        var payments = PaymentsOf(organizationId, propertyId);
        var (monthStart, monthEnd) = (StartOf(month), StartOf(month.AddMonths(1)));
        var collected = await payments
            .Where(p => p.Status == PaymentStatus.Confirmed && p.PaymentDate >= monthStart && p.PaymentDate < monthEnd)
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Amount = g.Sum(p => p.Amount) })
            .FirstOrDefaultAsync(cancellationToken);

        var awaiting = await payments
            .Where(p => p.Status == PaymentStatus.Pending
                && (p.Method == PaymentMethod.Cash || p.Method == PaymentMethod.BankTransfer))
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Amount = g.Sum(p => p.Amount) })
            .FirstOrDefaultAsync(cancellationToken);

        return new DashboardSummaryResponse
        {
            Month = month.FirstDay,
            Rooms = ToRooms(rooms),
            Leases = new DashboardLeasesResponse
            {
                Active = leaseCounts.GetValueOrDefault(LeaseStatus.Active),
                Draft = leaseCounts.GetValueOrDefault(LeaseStatus.Draft),
                ExpiringSoon = expiringCount,
                ExpiringLeases = expiringLeases
            },
            Billing = new DashboardBillingResponse
            {
                InvoiceCount = billing?.Count ?? 0,
                PaidInvoiceCount = billing?.PaidCount ?? 0,
                InvoicedAmount = billing?.Invoiced ?? 0,
                PaidAmount = billing?.Paid ?? 0,
                OutstandingAmount = (billing?.Invoiced ?? 0) - (billing?.Paid ?? 0)
            },
            Collections = new DashboardCollectionsResponse
            {
                ConfirmedCount = collected?.Count ?? 0,
                CollectedAmount = collected?.Amount ?? 0,
                AwaitingConfirmationCount = awaiting?.Count ?? 0,
                AwaitingConfirmationAmount = awaiting?.Amount ?? 0
            },
            Receivables = new DashboardReceivablesResponse
            {
                UnpaidInvoiceCount = receivables?.Count ?? 0,
                OutstandingAmount = receivables?.Outstanding ?? 0,
                OverdueInvoiceCount = receivables?.OverdueCount ?? 0,
                OverdueAmount = receivables?.Overdue ?? 0
            }
        };
    }

    public async Task<List<DashboardMonthlyRevenueResponse>> GetRevenueAsync(
        Guid organizationId,
        Guid? propertyId,
        BillingMonth from,
        BillingMonth to,
        CancellationToken cancellationToken = default)
    {
        var invoiced = await InvoicesOf(organizationId, propertyId)
            .Where(i => i.BillingMonth >= from && i.BillingMonth <= to)
            .GroupBy(i => i.BillingMonth)
            .Select(g => new
            {
                Month = g.Key,
                Invoiced = g.Sum(i => i.TotalAmount),
                Outstanding = g.Sum(i => i.TotalAmount - i.PaidAmount)
            })
            .ToDictionaryAsync(x => x.Month, cancellationToken);

        var (start, end) = (StartOf(from), StartOf(to.AddMonths(1)));
        var collected = await PaymentsOf(organizationId, propertyId)
            .Where(p => p.Status == PaymentStatus.Confirmed && p.PaymentDate >= start && p.PaymentDate < end)
            .GroupBy(p => new { p.PaymentDate.Year, p.PaymentDate.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Amount = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(x => (x.Year, x.Month), x => x.Amount, cancellationToken);

        return Enumerable.Range(0, from.MonthsUntil(to) + 1)
            .Select(offset => from.AddMonths(offset))
            .Select(month => new DashboardMonthlyRevenueResponse
            {
                Month = month.FirstDay,
                InvoicedAmount = invoiced.GetValueOrDefault(month)?.Invoiced ?? 0,
                CollectedAmount = collected.GetValueOrDefault((month.FirstDay.Year, month.FirstDay.Month)),
                OutstandingAmount = invoiced.GetValueOrDefault(month)?.Outstanding ?? 0
            })
            .ToList();
    }

    private static DashboardRoomsResponse ToRooms(Dictionary<RoomStatus, int> counts)
    {
        var total = counts.Values.Sum();
        var occupied = counts.GetValueOrDefault(RoomStatus.Occupied);
        var maintenance = counts.GetValueOrDefault(RoomStatus.Maintenance);
        var rentable = total - maintenance;

        return new DashboardRoomsResponse
        {
            Total = total,
            Available = counts.GetValueOrDefault(RoomStatus.Available),
            Reserved = counts.GetValueOrDefault(RoomStatus.Reserved),
            Occupied = occupied,
            Maintenance = maintenance,
            OccupancyRate = rentable == 0 ? 0 : Math.Round((decimal)occupied / rentable, 4)
        };
    }

    private static DateTimeOffset StartOf(BillingMonth month) =>
        new(month.FirstDay.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private IQueryable<Room> RoomsOf(Guid organizationId, Guid? propertyId)
    {
        var rooms = context.Rooms.Where(r => r.Property!.OrganizationId == organizationId);
        return propertyId is null ? rooms : rooms.Where(r => r.PropertyId == propertyId);
    }

    private IQueryable<Lease> LeasesOf(Guid organizationId, Guid? propertyId)
    {
        var leases = context.Leases.Where(l => l.OrganizationId == organizationId);
        return propertyId is null ? leases : leases.Where(l => l.Room!.PropertyId == propertyId);
    }

    private IQueryable<Invoice> InvoicesOf(Guid organizationId, Guid? propertyId)
    {
        var invoices = context.Invoices.Where(i => i.OrganizationId == organizationId && i.Status != InvoiceStatus.Cancelled);
        return propertyId is null ? invoices : invoices.Where(i => i.Lease!.Room!.PropertyId == propertyId);
    }

    private IQueryable<Payment> PaymentsOf(Guid organizationId, Guid? propertyId)
    {
        var payments = context.Payments.Where(p => p.Invoice!.OrganizationId == organizationId);
        return propertyId is null ? payments : payments.Where(p => p.Invoice!.Lease!.Room!.PropertyId == propertyId);
    }
}
