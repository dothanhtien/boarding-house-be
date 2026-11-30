namespace BoardingHouse.Application.DTOs.Dashboard;

public record DashboardBillingResponse
{
    public required int InvoiceCount { get; init; }
    public required int PaidInvoiceCount { get; init; }
    public required decimal InvoicedAmount { get; init; }
    public required decimal PaidAmount { get; init; }
    public required decimal OutstandingAmount { get; init; }
}
