using System.Linq.Expressions;
using BoardingHouse.Domain.Invoicing;

namespace BoardingHouse.Infrastructure.Queries;

internal static class InvoiceFilters
{
    // Invoice.IsAwaitingSend is the rule: change them together
    public static readonly Expression<Func<Invoice, bool>> AwaitingSend = i =>
        i.SentAt == null
        && i.TotalAmount - i.PaidAmount >= Invoice.SettlementTolerance
        && (i.Status == InvoiceStatus.Pending || i.Status == InvoiceStatus.Partial || i.Status == InvoiceStatus.Overdue);
}
