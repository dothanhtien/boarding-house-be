namespace BoardingHouse.Application.DTOs.DepositReturns;

public record CreateDepositReturnRequest
{
    public decimal DeductionAmount { get; init; }
    public string? DeductionReason { get; init; }
    public string? Note { get; init; }
}
