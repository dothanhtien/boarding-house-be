using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Notifications;

namespace BoardingHouse.Domain.Invoicing;

// One row per channel, the first send included; rows of one send share CreatedAt
public class InvoiceReminder : Entity
{
    public Guid InvoiceId { get; private set; }
    public Invoice? Invoice { get; private set; }

    public NotificationChannel Channel { get; private set; }

    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private InvoiceReminder() { }

    public InvoiceReminder(Guid invoiceId, NotificationChannel channel, Guid createdBy, DateTimeOffset now)
    {
        InvoiceId = invoiceId;
        Channel = channel;
        CreatedBy = createdBy;
        CreatedAt = now;
    }
}
