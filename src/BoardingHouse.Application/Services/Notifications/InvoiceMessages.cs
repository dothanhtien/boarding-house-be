using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Notifications;
using static BoardingHouse.Application.Services.Notifications.VietnameseFormat;

namespace BoardingHouse.Application.Services.Notifications;

public static class InvoiceMessages
{
    public static NotificationMessage Sent(Invoice invoice, NotificationRoom room, bool isFirstTime) => ForTenant(
        invoice,
        isFirstTime ? Heading("Invoice", invoice, room) : Heading("Payment reminder: invoice", invoice, room),
        $"Invoice {invoice.InvoiceNumber} ({room.PropertyName}): {Money(invoice.RemainingAmount)} to pay "
        + $"by {Date(invoice.DueDate)}.");

    public static NotificationMessage Overdue(Invoice invoice, NotificationRoom room)
    {
        var lateFee = invoice.LateFeeAmount > 0 ? $" (including a late fee of {Money(invoice.LateFeeAmount)})" : "";

        return ForTenant(
            invoice,
            Heading("Overdue invoice", invoice, room),
            $"Invoice {invoice.InvoiceNumber} ({room.PropertyName}) was due on {Date(invoice.DueDate)}: "
            + $"{Money(invoice.RemainingAmount)} left to pay{lateFee}.");
    }

    public static NotificationMessage PaymentReceived(Invoice invoice, NotificationRoom room, decimal amount) => ForTenant(
        invoice,
        $"Payment of {Money(amount)} received",
        Heading($"Invoice {invoice.InvoiceNumber}", invoice, room)
        + (invoice.Status == InvoiceStatus.Paid
            ? ": fully paid."
            : $": {Money(invoice.RemainingAmount)} left to pay."));

    private static string Heading(string prefix, Invoice invoice, NotificationRoom room) =>
        $"{prefix} for {Month(invoice.BillingMonth)}, room {room.RoomNumber}";

    private static NotificationMessage ForTenant(Invoice invoice, string title, string content) =>
        new(NotificationAudience.Tenant, title, content, NotificationEntityTypes.Invoice, invoice.Id);
}
