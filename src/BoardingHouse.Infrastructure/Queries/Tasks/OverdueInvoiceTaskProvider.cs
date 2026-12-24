using System.Globalization;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Queries.Tasks;

public class OverdueInvoiceTaskProvider(AppDbContext context) : ITaskProvider
{
    public string Kind => TaskKinds.OverdueInvoice;

    public async Task<IReadOnlyList<TaskSystemDetails>> ListOpenAsync(
        Guid organizationId, DateOnly today, Guid? roomId = null, CancellationToken cancellationToken = default)
    {
        var query = context.Invoices
            .IgnoreQueryFilters()
            .Where(i => i.DeletedAt == null
                && i.OrganizationId == organizationId
                && i.Status == InvoiceStatus.Overdue);
        if (roomId is { } id)
        {
            query = query.Where(i => i.Lease!.RoomId == id);
        }

        var invoices = await query
            .Select(i => new
            {
                i.Id,
                i.InvoiceNumber,
                i.DueDate,
                OutstandingAmount = i.TotalAmount - i.PaidAmount,
                i.Lease!.RoomId,
                i.Lease.Room!.RoomNumber,
                i.Lease.Room.PropertyId
            })
            .ToListAsync(cancellationToken);

        return invoices
            .Select(i => new TaskSystemDetails(
                Kind,
                $"{Kind}:{i.Id}",
                i.PropertyId,
                i.RoomId,
                $"Collect overdue invoice {i.InvoiceNumber} of room {i.RoomNumber}",
                TaskPriority.High,
                i.DueDate,
                TaskEntityTypes.Invoice,
                i.Id,
                new Dictionary<string, string>
                {
                    ["invoiceNumber"] = i.InvoiceNumber,
                    // decimal(18,2) reads back as 3000000.00: drop the trailing zeros
                    ["outstandingAmount"] = i.OutstandingAmount.ToString("0.##", CultureInfo.InvariantCulture)
                }))
            .ToList();
    }
}
