using System.Net;
using BoardingHouse.Application.DTOs.Invoices;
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
    public async Task GetRecipients_OtherOrganization_Returns404()
    {
        var invoice = await CreateEditableInvoiceAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await otherClient.GetAsync($"/api/invoices/{invoice.Id}/recipients")).StatusCode);
    }
}
