using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Services.Notifications;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Services.Notifications;

public class InvoiceMessagesTests
{
    private static readonly NotificationRoom Room = new("101", "Hoa Mai House");

    private static Invoice NewInvoice(decimal paidAmount = 0) => TestEntities.New<Invoice>(new
    {
        InvoiceNumber = "INV-202612-0001",
        BillingMonth = BillingMonth.FromFirstDay(new DateOnly(2026, 12, 1)),
        DueDate = new DateOnly(2027, 1, 5),
        TotalAmount = 1_234_000m,
        PaidAmount = paidAmount
    });

    [Fact]
    public void Sent_FirstTime()
    {
        var invoice = NewInvoice();

        var message = InvoiceMessages.Sent(invoice, Room, isFirstTime: true);

        Assert.Equal("Invoice for 12/2026, room 101", message.Title);
        Assert.Equal("Invoice INV-202612-0001 (Hoa Mai House): 1.234.000 ₫ to pay by 05/01/2027.", message.Content);
        Assert.Equal(
            (NotificationAudience.Tenant, NotificationEntityTypes.Invoice, (Guid?)invoice.Id),
            (message.Audience, message.EntityType, message.EntityId));
    }

    [Fact]
    public void Sent_Again_RemindsOfWhatIsLeft()
    {
        var message = InvoiceMessages.Sent(NewInvoice(paidAmount: 234_000), Room, isFirstTime: false);

        Assert.Equal("Payment reminder: invoice for 12/2026, room 101", message.Title);
        Assert.Contains("1.000.000 ₫ to pay by", message.Content);
    }
}
