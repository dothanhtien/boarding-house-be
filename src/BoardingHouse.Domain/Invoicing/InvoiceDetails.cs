namespace BoardingHouse.Domain.Invoicing;

public sealed record InvoiceDetails(decimal DiscountAmount, string? DiscountReason, string? Notes, DateOnly DueDate);
