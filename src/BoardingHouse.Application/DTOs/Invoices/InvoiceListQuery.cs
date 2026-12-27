using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Domain.Invoicing;

namespace BoardingHouse.Application.DTOs.Invoices;

public record InvoiceListQuery : ListQuery
{
    public Guid? OrganizationId { get; init; }
    public Guid? PropertyId { get; init; }
    public Guid? RoomId { get; init; }
    public Guid? LeaseId { get; init; }
    public InvoiceStatus? Status { get; init; }
    public DateOnly? BillingMonth { get; init; }

    // Unsent and still payable; false does not filter
    public bool AwaitingSend { get; init; }
}
