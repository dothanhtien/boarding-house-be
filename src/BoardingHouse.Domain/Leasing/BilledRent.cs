using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Leasing;

public sealed record BilledRent(string InvoiceNumber, BillingPeriod Period);
