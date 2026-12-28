namespace BoardingHouse.Domain.Payments;

public sealed record DepositReturnDetails(decimal DeductionAmount, string? DeductionReason, string? Note);
