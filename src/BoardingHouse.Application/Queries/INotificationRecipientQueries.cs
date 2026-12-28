using BoardingHouse.Application.DTOs.Invoices;

namespace BoardingHouse.Application.Queries;

public sealed record NotificationRoom(string RoomNumber, string PropertyName);

// Only returns active users
public interface INotificationRecipientQueries
{
    // Tenants who can open the invoice and have not moved out; if none, the last to leave
    Task<List<InvoiceRecipientResponse>> ListInvoiceRecipientsAsync(
        Guid invoiceId, DateOnly today, CancellationToken cancellationToken = default);

    // The representative and the payer, if they can open the invoice
    Task<List<Guid>> ListPaymentRecipientIdsAsync(
        Guid invoiceId, Guid? payerUserId, CancellationToken cancellationToken = default);

    Task<List<Guid>> ListRepresentativeIdsAsync(Guid leaseId, CancellationToken cancellationToken = default);

    Task<List<Guid>> ListOrganizationAdminIdsAsync(Guid organizationId, CancellationToken cancellationToken = default);

    Task<NotificationRoom> GetRoomOfLeaseAsync(Guid leaseId, CancellationToken cancellationToken = default);

    Task<NotificationRoom> GetRoomAsync(Guid roomId, CancellationToken cancellationToken = default);
}
