using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Services;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Notifications;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers.Invoices;

public class InvoiceSendingIntegrationTests(PostgresApiFactory factory) : InvoiceIntegrationTestBase(factory)
{
    private async Task<List<InvoiceRecipientResponse>> GetRecipientsAsync(Guid invoiceId)
    {
        var response = await Client.GetAsync($"/api/invoices/{invoiceId}/recipients");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<List<InvoiceRecipientResponse>>(response);
    }

    private Task<HttpResponseMessage> SendAsync(Guid invoiceId, HttpClient? client = null) =>
        (client ?? Client).PostAsync($"/api/invoices/{invoiceId}/send", null);

    private async Task<InvoiceDetailResponse> SendOkAsync(Guid invoiceId)
    {
        var response = await SendAsync(invoiceId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<InvoiceDetailResponse>(response);
    }

    private async Task<List<InvoiceReminder>> ListRemindersAsync(Guid invoiceId)
    {
        using var scope = Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().InvoiceReminders
            .AsNoTracking()
            .Where(r => r.InvoiceId == invoiceId)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync();
    }

    [Fact]
    public async Task GetRecipients_ReturnsTheTenantsWhoLiveThereAndSeeTheInvoice()
    {
        var lease = await CreateActiveLeaseAsync();
        var invoice = await CreateOkAsync(Request(lease.Id));
        var representativeId = await GetRepresentativeIdAsync(lease.Id);
        var roommateId = await AddTenantAsync(lease.Id, "Roommate without email");
        await UpdateUserAsync(roommateId, new { Email = (string?)null });
        await AddTenantAsync(lease.Id, "Moved out", leftDate: Today.AddDays(-1));
        await AddTenantAsync(lease.Id, "Moves in later", joinedDate: CurrentMonth.AddMonths(1));
        var inactiveId = await AddTenantAsync(lease.Id, "Inactive");
        await UpdateUserAsync(inactiveId, new { IsActive = false });

        var recipients = await GetRecipientsAsync(invoice.Id);

        Assert.Equal(
            [(roommateId, false), (representativeId, true)], recipients.Select(r => (r.UserId, r.CanReceiveEmail)));
    }

    [Fact]
    public async Task GetRecipients_LastInvoiceOfAnEndedLease_ReturnsTheLastToLeaveWhoCanOpenIt()
    {
        var lease = await CreateLeaseMovedOutLastMonthAsync();
        var invoice = await CreateOkAsync(Request(lease.Id));
        var tenantId = await GetRepresentativeIdAsync(lease.Id);
        await AddTenantAsync(lease.Id, "Left earlier", leftDate: PreviousMonth.AddDays(3));

        Assert.Equal(tenantId, Assert.Single(await GetRecipientsAsync(invoice.Id)).UserId);

        var tenantClient = await LoginAsUserAsync(tenantId);
        Assert.Equal(HttpStatusCode.OK, (await tenantClient.GetAsync($"/api/me/invoices/{invoice.Id}")).StatusCode);
    }

    [Fact]
    public async Task GetRecipients_LeaseNotStartedYet_ReturnsItsTenant()
    {
        var nextMonth = CurrentMonth.AddMonths(1);
        var lease = await CreateActiveLeaseAsync(startDate: nextMonth);
        var invoice = await CreateOkAsync(Request(lease.Id, nextMonth));

        Assert.Equal(
            await GetRepresentativeIdAsync(lease.Id), Assert.Single(await GetRecipientsAsync(invoice.Id)).UserId);
    }

    [Fact]
    public async Task GetRecipients_OtherOrganization_Returns404()
    {
        var invoice = await CreateEditableInvoiceAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await otherClient.GetAsync($"/api/invoices/{invoice.Id}/recipients")).StatusCode);
    }

    [Fact]
    public async Task Send_Twice_KeepsTheFirstDateAndNotifiesEachTime()
    {
        var lease = await CreateActiveLeaseAsync();
        var invoice = await CreateOkAsync(Request(lease.Id));
        var tenantId = await GetRepresentativeIdAsync(lease.Id);

        var first = await SendOkAsync(invoice.Id);
        var second = await SendOkAsync(invoice.Id);

        Assert.NotNull(first.SentAt);
        Assert.Equal(first.SentAt, second.SentAt);

        var sends = (await ListRemindersAsync(invoice.Id)).GroupBy(r => r.CreatedAt).ToList();
        Assert.Equal(2, sends.Count);
        Assert.All(sends, send => Assert.Equal(
            [NotificationChannel.InApp, NotificationChannel.Email], send.Select(r => r.Channel).Order()));
        Assert.All(sends.SelectMany(s => s), r => Assert.Equal(ActorId, r.CreatedBy));

        var notifications = await Factory.ListNotificationsAsync();
        Assert.Equal(4, notifications.Count);
        Assert.All(notifications, n => Assert.Equal(
            (tenantId, (Guid?)OrganizationId, NotificationAudience.Tenant, NotificationEntityTypes.Invoice, (Guid?)invoice.Id),
            (n.UserId, n.OrganizationId, n.Audience, n.EntityType, n.EntityId)));
        Assert.StartsWith("Invoice for", notifications[0].Title);
        Assert.StartsWith("Payment reminder: invoice for", notifications[^1].Title);
        Assert.Contains("3.000.000 VND", notifications[0].Content);
    }

    [Fact]
    public async Task Send_TheEmailLinksToTheInvoiceInThePortal()
    {
        var invoice = await CreateEditableInvoiceAsync();
        await SendOkAsync(invoice.Id);

        using (var scope = Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DispatchPendingNotificationsJob>().RunAsync();
        }

        Assert.Contains(
            $"href=\"{PostgresApiFactory.PortalBaseUrl}/tenant-portal/invoices/{invoice.Id}\"",
            Assert.Single(Factory.Email.Sent).HtmlBody);
    }

    [Fact]
    public async Task Send_NobodyHasAUsableEmail_RecordsTheInAppChannelOnly()
    {
        var lease = await CreateActiveLeaseAsync();
        var invoice = await CreateOkAsync(Request(lease.Id));
        await UpdateUserAsync(await GetRepresentativeIdAsync(lease.Id), new { Email = (string?)null });

        await SendOkAsync(invoice.Id);

        Assert.Equal(NotificationChannel.InApp, Assert.Single(await ListRemindersAsync(invoice.Id)).Channel);
    }

    [Fact]
    public async Task Send_NobodyCanReceiveIt_Returns409AndLeavesItUnsent()
    {
        var lease = await CreateActiveLeaseAsync();
        var invoice = await CreateOkAsync(Request(lease.Id));
        await UpdateUserAsync(await GetRepresentativeIdAsync(lease.Id), new { IsActive = false });

        var response = await SendAsync(invoice.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Null((await GetOkAsync(invoice.Id)).SentAt);
        Assert.Empty(await ListRemindersAsync(invoice.Id));
    }

    [Fact]
    public async Task Send_CancelledInvoice_Returns409()
    {
        var invoice = await CreateEditableInvoiceAsync();
        await CancelOkAsync(invoice.Id);

        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(invoice.Id)).StatusCode);
    }

    [Fact]
    public async Task Send_OtherOrganization_Returns404()
    {
        var invoice = await CreateEditableInvoiceAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(invoice.Id, otherClient)).StatusCode);
    }

    [Fact]
    public async Task GetReminders_ReturnsEverySendNewestFirst_WithoutActorWhenTheSystemSentIt()
    {
        var invoice = await CreateEditableInvoiceAsync();
        await SendOkAsync(invoice.Id);
        using (var scope = Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<InvoiceSender>().TrySendAsync(
                invoice.Id, (_, _) => Task.FromResult(true), SentinelActors.System, CancellationToken.None);
        }

        var response = await Client.GetAsync($"/api/invoices/{invoice.Id}/reminders");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reminders = await ReadDataAsync<List<InvoiceReminderResponse>>(response);
        Assert.Equal([null, null, ActorId, ActorId], reminders.Select(r => r.CreatedBy));
        Assert.True(reminders[0].CreatedAt > reminders[^1].CreatedAt);
    }

    [Fact]
    public async Task GetReminders_OtherOrganization_Returns404()
    {
        var invoice = await CreateEditableInvoiceAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await otherClient.GetAsync($"/api/invoices/{invoice.Id}/reminders")).StatusCode);
    }

    [Fact]
    public async Task List_AwaitingSend_ReturnsTheUnsentInvoicesWithSomethingToPay()
    {
        var waiting = new List<Guid>();
        foreach (var status in Enum.GetValues<InvoiceStatus>())
        {
            var roomId = await Client.CreateRoomAsync(PropertyId, $"2{(int)status}");
            var invoice = await CreateOkAsync(Request((await CreateActiveLeaseAsync(roomId: roomId)).Id));
            await SetInvoiceStateAsync(invoice.Id, status);
            if (status is not (InvoiceStatus.Paid or InvoiceStatus.Cancelled))
            {
                waiting.Add(invoice.Id);
            }
        }

        await SendOkAsync((await CreateEditableInvoiceAsync()).Id);
        var freeRoomId = await Client.CreateRoomAsync(PropertyId, "301");
        await CreateOkAsync(Request((await CreateActiveLeaseAsync(roomId: freeRoomId)).Id) with
        {
            DiscountAmount = 3_000_000,
            DiscountReason = "First month free"
        });

        var page = await ReadDataAsync<PagedResult<InvoiceResponse>>(
            await Client.GetAsync($"/api/invoices?organizationId={OrganizationId}&awaitingSend=true"));

        Assert.Equal(waiting.Order(), page.Items.Select(i => i.Id).Order());
    }
}
