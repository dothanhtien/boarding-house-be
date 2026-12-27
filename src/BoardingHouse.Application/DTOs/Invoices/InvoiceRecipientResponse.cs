namespace BoardingHouse.Application.DTOs.Invoices;

public record InvoiceRecipientResponse
{
    public required Guid UserId { get; init; }
    public required string FullName { get; init; }
    public required bool CanReceiveEmail { get; init; }
}
