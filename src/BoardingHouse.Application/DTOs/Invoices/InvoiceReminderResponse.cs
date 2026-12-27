using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.DTOs.Invoices;

// One row per channel; rows of one send share CreatedAt
public record InvoiceReminderResponse
{
    public required Guid Id { get; init; }
    public required NotificationChannel Channel { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }

    // Null when the system sent it
    public required Guid? CreatedBy { get; init; }
}
