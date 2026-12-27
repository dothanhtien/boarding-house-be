namespace BoardingHouse.Application.DTOs.Invoices;

public record SendInvoicesRequest
{
    public DateOnly? BillingMonth { get; init; }
}
