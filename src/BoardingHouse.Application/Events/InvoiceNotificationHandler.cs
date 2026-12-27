using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Application.Events;

public class InvoiceNotificationHandler(
    IInvoiceRepository invoiceRepository,
    INotificationRecipientQueries recipientQueries,
    INotificationPublisher notificationPublisher)
    : IDomainEventHandler<InvoiceSent>, IDomainEventHandler<InvoiceBecameOverdue>, IDomainEventHandler<InvoicePaymentApplied>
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

    public async Task HandleAsync(InvoiceBecameOverdue domainEvent, CancellationToken cancellationToken)
    {
        var invoice = await LoadAsync(domainEvent.InvoiceId, cancellationToken);
        if (invoice.Status != InvoiceStatus.Overdue)
        {
            return;
        }

        var recipients = await recipientQueries.ListInvoiceRecipientsAsync(
            invoice.Id, DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);
        var room = await recipientQueries.GetRoomOfLeaseAsync(invoice.LeaseId, cancellationToken);

        await notificationPublisher.PublishAsync(
            recipients.Select(r => r.UserId).ToList(),
            InvoiceMessages.Overdue(invoice, room),
            [NotificationChannel.InApp, NotificationChannel.Email],
            invoice.OrganizationId,
            cancellationToken);
    }

    public async Task HandleAsync(InvoicePaymentApplied domainEvent, CancellationToken cancellationToken)
    {
        var invoice = await LoadAsync(domainEvent.InvoiceId, cancellationToken);
        var userIds = await recipientQueries.ListRepresentativeIdsAsync(invoice.LeaseId, cancellationToken);
        if (domainEvent.PayerUserId is { } payerId)
        {
            userIds = userIds.Append(payerId).Distinct().ToList();
        }

        var room = await recipientQueries.GetRoomOfLeaseAsync(invoice.LeaseId, cancellationToken);

        await notificationPublisher.PublishAsync(
            userIds,
            InvoiceMessages.PaymentReceived(invoice, room, domainEvent.Amount),
            [NotificationChannel.InApp],
            invoice.OrganizationId,
            cancellationToken);
    }

    // Already tracked, so this returns it with its unsaved changes
    private async Task<Invoice> LoadAsync(Guid invoiceId, CancellationToken cancellationToken) =>
        await invoiceRepository.GetByIdAsync(invoiceId, cancellationToken)
            ?? throw new InvalidOperationException($"Invoice '{invoiceId}' not found");
}
