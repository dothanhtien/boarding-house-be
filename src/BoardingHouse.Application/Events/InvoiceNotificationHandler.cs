using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Invoicing;

namespace BoardingHouse.Application.Events;

public class InvoiceNotificationHandler(
    IInvoiceRepository invoiceRepository,
    INotificationRecipientQueries recipientQueries,
    INotificationPublisher notificationPublisher) : IDomainEventHandler<InvoiceSent>
{
    public async Task HandleAsync(InvoiceSent domainEvent, CancellationToken cancellationToken)
    {
        var invoice = await LoadAsync(domainEvent.InvoiceId, cancellationToken);
        var room = await recipientQueries.GetRoomOfLeaseAsync(invoice.LeaseId, cancellationToken);

        await notificationPublisher.PublishAsync(
            domainEvent.RecipientIds,
            InvoiceMessages.Sent(invoice, room, domainEvent.IsFirstTime),
            domainEvent.Channels,
            invoice.OrganizationId,
            cancellationToken);
    }

    // Already tracked, so this returns it with its unsaved changes
    private async Task<Invoice> LoadAsync(Guid invoiceId, CancellationToken cancellationToken) =>
        await invoiceRepository.GetByIdAsync(invoiceId, cancellationToken)
            ?? throw new InvalidOperationException($"Invoice '{invoiceId}' not found");
}
