namespace BoardingHouse.Application.DTOs.Dashboard;

public record DashboardReceivablesResponse
{
    public required int UnpaidInvoiceCount { get; init; }
    public required decimal OutstandingAmount { get; init; }
    public required int OverdueInvoiceCount { get; init; }
    public required decimal OverdueAmount { get; init; }
}
