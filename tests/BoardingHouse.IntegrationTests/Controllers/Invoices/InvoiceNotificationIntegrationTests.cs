using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.DTOs.Payments;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers.Invoices;

public class InvoiceNotificationIntegrationTests(PostgresApiFactory factory) : InvoiceIntegrationTestBase(factory)
{
    // Rent 3,000,000
    private async Task<InvoiceDetailResponse> CreateInvoiceDueAsync(DateOnly dueDate)
    {
        var invoice = await CreateOkAsync(Request((await CreateActiveLeaseAsync()).Id));
        await SetDueDateAsync(invoice.Id, dueDate);
        return invoice;
    }

    private async Task PayAsync(Guid invoiceId, decimal amount, Guid? payerUserId = null)
    {
        var response = await Client.PostAsJsonAsync(
            $"/api/invoices/{invoiceId}/payments",
            new RecordPaymentRequest
            {
                Amount = amount,
                Method = PaymentMethod.Cash,
                PaymentDate = DateTimeOffset.UtcNow.AddMinutes(-1),
                PayerUserId = payerUserId,
                Confirm = true
            },
            JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task SetRepresentativeAsync(Guid userId, bool isRepresentative)
    {
        using var scope = Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await context.LeaseTenants.SingleAsync(t => t.UserId == userId)).SetRepresentative(isRepresentative);
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task MarkOverdueInvoicesJob_NotifiesTheTenantOnce()
    {
        var invoice = await CreateInvoiceDueAsync(Today.AddDays(-1));

        await RunMarkOverdueInvoicesJobAsync();
        await RunMarkOverdueInvoicesJobAsync();

        var tenantId = await GetRepresentativeIdAsync(invoice.LeaseId);
        var notifications = await Factory.ListNotificationsAsync();
        Assert.Equal([NotificationChannel.InApp, NotificationChannel.Email], notifications.Select(n => n.Channel).Order());
        Assert.All(notifications, n =>
        {
            Assert.Equal((tenantId, (Guid?)invoice.Id), (n.UserId, n.EntityId));
            Assert.StartsWith("Overdue invoice for", n.Title);
        });
    }

    [Fact]
    public async Task BecomingOverdue_RolledBack_NotifiesNobody()
    {
        var invoice = await CreateInvoiceDueAsync(Today.AddDays(-1));
        using var scope = Factory.Services.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var loaded = await scope.ServiceProvider.GetRequiredService<IInvoiceRepository>().GetAggregateForUpdateAsync(invoice.Id, ct);
            loaded!.RefreshStatus(Today, LateFeePolicy.None, changedBy: null, DateTimeOffset.UtcNow);
            await unitOfWork.SaveChangesAsync(ct);
            throw new InvalidOperationException("Later failure");
        }));

        Assert.Empty(await Factory.ListNotificationsAsync());
        Assert.Equal(InvoiceStatus.Pending, (await GetOkAsync(invoice.Id)).Status);
    }

    [Fact]
    public async Task PaymentConfirmed_NotifiesThePayerAndTheRepresentativeInApp()
    {
        var invoice = await CreateInvoiceDueAsync(Today.AddDays(30));
        var payerId = await AddTenantAsync(invoice.LeaseId, "Roommate");

        await PayAsync(invoice.Id, 1_000_000, payerId);

        var representativeId = await GetRepresentativeIdAsync(invoice.LeaseId);
        var notifications = await Factory.ListNotificationsAsync();
        Assert.Equal(new[] { payerId, representativeId }.Order(), notifications.Select(n => n.UserId).Order());
        Assert.All(notifications, n =>
        {
            Assert.Equal(NotificationChannel.InApp, n.Channel);
            Assert.Equal("Payment of 1.000.000 VND received", n.Title);
            Assert.EndsWith(": 2.000.000 VND left to pay.", n.Content);
        });
    }

    [Fact]
    public async Task PaymentConfirmed_ByTheRepresentative_NotifiesThemOnce()
    {
        var invoice = await CreateInvoiceDueAsync(Today.AddDays(30));

        await PayAsync(invoice.Id, 1_000_000, await GetRepresentativeIdAsync(invoice.LeaseId));

        Assert.Single(await Factory.ListNotificationsAsync());
    }

    [Fact]
    public async Task PaymentConfirmed_RepresentativeWhoCannotOpenTheInvoice_IsNotNotified()
    {
        var invoice = await CreateInvoiceDueAsync(Today.AddDays(30));
        var payerId = await GetRepresentativeIdAsync(invoice.LeaseId);
        var newcomerId = await AddTenantAsync(invoice.LeaseId, "Newcomer", joinedDate: CurrentMonth.AddMonths(1));
        await SetRepresentativeAsync(payerId, false);
        await SetRepresentativeAsync(newcomerId, true);

        await PayAsync(invoice.Id, 1_000_000, payerId);

        Assert.Equal(payerId, Assert.Single(await Factory.ListNotificationsAsync()).UserId);
    }

    [Fact]
    public async Task PaymentConfirmed_SettlingALateInvoiceBeforeTheJobRuns_DoesNotSayItIsOverdue()
    {
        var invoice = await CreateInvoiceDueAsync(Today.AddDays(-1));

        await PayAsync(invoice.Id, 3_000_000);

        Assert.Equal(InvoiceStatus.Paid, (await GetOkAsync(invoice.Id)).Status);
        Assert.EndsWith(": fully paid.", Assert.Single(await Factory.ListNotificationsAsync()).Content);
    }
}
