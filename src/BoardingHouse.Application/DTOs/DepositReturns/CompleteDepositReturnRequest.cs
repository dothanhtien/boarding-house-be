using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.DTOs.DepositReturns;

public record CompleteDepositReturnRequest
{
    public decimal? ReturnedAmount { get; init; }
    public PaymentMethod? Method { get; init; }
    public DateTimeOffset? ReturnedAt { get; init; }
    public string? TransactionReference { get; init; }
}
