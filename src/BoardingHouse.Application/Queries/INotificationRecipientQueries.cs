using BoardingHouse.Application.DTOs.Invoices;

namespace BoardingHouse.Application.Queries;

public sealed record NotificationRoom(string RoomNumber, string PropertyName);

// Only returns active users
public interface INotificationRecipientQueries
{
    // Tenants who can open the invoice and still live there; if none, the last to leave
    Task<List<InvoiceRecipientResponse>> ListInvoiceRecipientsAsync(
        Guid invoiceId, DateOnly today, CancellationToken cancellationToken = default);

    Task<List<Guid>> ListRepresentativeIdsAsync(Guid leaseId, CancellationToken cancellationToken = default);

    Task<NotificationRoom> GetRoomOfLeaseAsync(Guid leaseId, CancellationToken cancellationToken = default);
}
