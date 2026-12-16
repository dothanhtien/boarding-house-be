using System.Diagnostics.CodeAnalysis;

namespace BoardingHouse.Application.DTOs.DepositReturns;

public record DepositReturnDetailResponse : DepositReturnResponse
{
    public DepositReturnDetailResponse() { }

    [SetsRequiredMembers]
    public DepositReturnDetailResponse(DepositReturnResponse depositReturn) : base(depositReturn) { }

    public List<DepositReturnUnpaidInvoiceResponse> UnpaidInvoices { get; init; } = [];
    public decimal SuggestedDeduction { get; init; }
    public int UninvoicedReadingCount { get; init; }
}
