using Microsoft.EntityFrameworkCore;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Queries;

// Read-side mirror of StayPeriod; shared so that nobody is sent a link they cannot open
internal static class TenantStays
{
    internal sealed class Stay
    {
        public Guid UserId { get; init; }
        public Guid LeaseId { get; init; }
        public LeaseStatus LeaseStatus { get; init; }
        public bool IsRepresentative { get; init; }
        public DateOnly From { get; init; }
        public DateOnly? To { get; init; }

        // One month past To for a tenant who stayed to the end of a closed lease: its last invoice and move-out reading
        // fall in the month after the stay
        public DateOnly? BilledTo { get; init; }
    }

    public static IQueryable<Stay> Stays(AppDbContext context) =>
        context.LeaseTenants
            .IgnoreQueryFilters()
            .Where(t => t.DeletedAt == null && t.Lease!.DeletedAt == null && t.Lease.Status != LeaseStatus.Draft)
            .Select(t => new Stay
            {
                UserId = t.UserId,
                LeaseId = t.LeaseId,
                LeaseStatus = t.Lease!.Status,
                IsRepresentative = t.IsRepresentative,
                From = t.JoinedDate ?? t.Lease.StartDate,
                To = t.LeftDate,
                BilledTo = (t.Lease.Status == LeaseStatus.Expired || t.Lease.Status == LeaseStatus.Terminated)
                    && t.LeftDate == t.Lease.Tenants.Where(x => x.DeletedAt == null).Max(x => x.LeftDate)
                        ? t.LeftDate!.Value.AddMonths(1)
                        : t.LeftDate
            });

    public static IQueryable<Invoice> InvoicesVisibleTo(AppDbContext context, Guid userId)
    {
        var stays = Stays(context).Where(s => s.UserId == userId);
        return context.Invoices
            .IgnoreQueryFilters()
            .Where(i => i.DeletedAt == null
                && stays.Any(s => s.LeaseId == i.LeaseId
                    && s.From < EF.Property<DateOnly>(i, nameof(Invoice.BillingMonth)).AddMonths(1)
                    && (s.BilledTo == null || s.BilledTo >= EF.Property<DateOnly>(i, nameof(Invoice.BillingMonth)))));
    }

    // Same condition as InvoicesVisibleTo, from the invoice's side: change them together
    public static IQueryable<Stay> StaysThatSeeInvoice(AppDbContext context, Guid invoiceId) =>
        Stays(context)
            .Where(s => context.Invoices.Any(i => i.Id == invoiceId
                && i.DeletedAt == null
                && s.LeaseId == i.LeaseId
                && s.From < EF.Property<DateOnly>(i, nameof(Invoice.BillingMonth)).AddMonths(1)
                && (s.BilledTo == null || s.BilledTo >= EF.Property<DateOnly>(i, nameof(Invoice.BillingMonth)))));
}
