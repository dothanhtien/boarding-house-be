namespace BoardingHouse.Domain.Payments;

public sealed record DepositCollection(decimal Collected, string? UnpaidInvoiceNumber);
