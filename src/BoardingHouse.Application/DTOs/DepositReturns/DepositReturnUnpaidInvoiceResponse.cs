namespace BoardingHouse.Application.DTOs.DepositReturns;

public record DepositReturnUnpaidInvoiceResponse
{
    public required Guid Id { get; init; }
    public required string InvoiceNumber { get; init; }
    public required DateOnly BillingMonth { get; init; }
    public required decimal RemainingAmount { get; init; }
}
