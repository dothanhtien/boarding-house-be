using System.Net;
using System.Net.Http.Json;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.DTOs.Invoices;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers.Invoices;

public class InvoiceCancelIntegrationTests(PostgresApiFactory factory) : InvoiceIntegrationTestBase(factory)
{
    private Task<HttpResponseMessage> ListStatusHistoriesAsync(Guid id, HttpClient? client = null) =>
        (client ?? Client).GetAsync($"/api/invoices/{id}/status-histories");

    private async Task<List<InvoiceStatusHistoryResponse>> ListStatusHistoriesOkAsync(Guid id, HttpClient? client = null)
    {
        var response = await ListStatusHistoriesAsync(id, client);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<List<InvoiceStatusHistoryResponse>>(response);
    }

    private async Task AddStatusHistoryAsync(InvoiceStatusHistory history)
    {
        using var scope = Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.InvoiceStatusHistories.Add(history);
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task Cancel_UnpaidInvoice_CancelsKeepsTheNumberAndRecordsTheReason()
    {
        var created = await CreateEditableInvoiceAsync();

        var invoice = await CancelOkAsync(created.Id, "  Wrong meter reading  ");

        Assert.Equal(InvoiceStatus.Cancelled, invoice.Status);
        Assert.Equal(created.InvoiceNumber, invoice.InvoiceNumber);
        Assert.Equal(created.TotalAmount, invoice.TotalAmount);
        Assert.Equal(created.Items.Count, invoice.Items.Count);
        Assert.Equal(InvoiceStatus.Cancelled, (await GetOkAsync(created.Id)).Status);
        var history = await GetLastStatusHistoryAsync(created.Id);
        Assert.Equal(InvoiceStatus.Pending, history.OldStatus);
        Assert.Equal(InvoiceStatus.Cancelled, history.NewStatus);
        Assert.Equal("Wrong meter reading", history.Reason);
        Assert.Equal(ActorId, history.ChangedBy);
    }

    [Fact]
    public async Task Cancel_OverdueUnpaidInvoice_Cancels()
    {
        var created = await CreateEditableInvoiceAsync();
        await SetInvoiceStateAsync(created.Id, InvoiceStatus.Overdue);

        var invoice = await CancelOkAsync(created.Id);

        Assert.Equal(InvoiceStatus.Cancelled, invoice.Status);
        Assert.Equal(InvoiceStatus.Overdue, (await GetLastStatusHistoryAsync(created.Id)).OldStatus);
    }

    [Fact]
    public async Task Cancel_ThenCreateTheSameMonth_UsesTheNextNumber()
    {
        var lease = await CreateActiveLeaseAsync();
        var cancelled = await CreateOkAsync(Request(lease.Id));
        await CancelOkAsync(cancelled.Id);

        var invoice = await CreateOkAsync(Request(lease.Id));

        Assert.Equal($"INV-{CurrentMonth:yyyyMM}-0002", invoice.InvoiceNumber);
        Assert.Equal(InvoiceStatus.Cancelled, (await GetOkAsync(cancelled.Id)).Status);
    }

    [Fact]
    public async Task Cancel_ThenPatch_ReturnsConflict()
    {
        var created = await CreateEditableInvoiceAsync();
        await CancelOkAsync(created.Id);

        var response = await PatchAsync(created.Id, new UpdateInvoiceRequest { Notes = "x" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData(InvoiceStatus.Partial, 1_000)]
    [InlineData(InvoiceStatus.Paid, 3_050_000)]
    public async Task Cancel_WithConfirmedPayments_ReturnsConflict(InvoiceStatus status, int paidAmount)
    {
        var created = await CreateEditableInvoiceAsync();
        await SetInvoiceStateAsync(created.Id, status, paidAmount);

        var response = await CancelAsync(created.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("An invoice with confirmed payments cannot be cancelled", await ReadTitleAsync(response));
        Assert.Equal(status, (await GetOkAsync(created.Id)).Status);
        Assert.Single(await GetStatusHistoriesAsync(created.Id));
    }

    [Fact]
    public async Task Cancel_AlreadyCancelled_ReturnsConflict()
    {
        var created = await CreateEditableInvoiceAsync();
        await CancelOkAsync(created.Id);

        var response = await CancelAsync(created.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("The invoice is already cancelled", await ReadTitleAsync(response));
        Assert.Equal(2, (await GetStatusHistoriesAsync(created.Id)).Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Cancel_BlankReason_ReturnsBadRequest(string reason)
    {
        var created = await CreateEditableInvoiceAsync();

        var response = await CancelAsync(created.Id, reason);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadErrorsAsync(response)).TryGetProperty("reason", out _));
        Assert.Equal(InvoiceStatus.Pending, (await GetOkAsync(created.Id)).Status);
    }

    [Fact]
    public async Task Cancel_ReasonTooLong_ReturnsBadRequest()
    {
        var created = await CreateEditableInvoiceAsync();

        var response = await CancelAsync(created.Id, new string('a', Invoice.CancelReasonMaxLength + 1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(InvoiceStatus.Pending, (await GetOkAsync(created.Id)).Status);
    }

    [Fact]
    public async Task Cancel_MissingBody_ReturnsBadRequest()
    {
        var created = await CreateEditableInvoiceAsync();

        var response = await Client.PostAsJsonAsync($"/api/invoices/{created.Id}/cancel", new { }, JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(InvoiceStatus.Pending, (await GetOkAsync(created.Id)).Status);
    }

    [Fact]
    public async Task Cancel_OrganizationAdmin_ReturnsOk()
    {
        var created = await CreateEditableInvoiceAsync();
        var adminClient = await Factory.CreateOrganizationMemberClientAsync(OrganizationId, RoleSlugs.OrganizationAdmin);

        var response = await CancelAsync(created.Id, client: adminClient);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(InvoiceStatus.Cancelled, (await ReadDataAsync<InvoiceDetailResponse>(response)).Status);
    }

    [Fact]
    public async Task Cancel_OrganizationStaff_ReturnsForbidden()
    {
        var created = await CreateEditableInvoiceAsync();
        var staffClient = await Factory.CreateOrganizationMemberClientAsync(OrganizationId);

        var response = await CancelAsync(created.Id, client: staffClient);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(InvoiceStatus.Pending, (await GetOkAsync(created.Id)).Status);
    }

    [Fact]
    public async Task Cancel_PlatformStaff_ReturnsForbidden()
    {
        var created = await CreateEditableInvoiceAsync();
        var staffClient = await Factory.CreatePlatformStaffClientAsync();

        var response = await CancelAsync(created.Id, client: staffClient);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(InvoiceStatus.Pending, (await GetOkAsync(created.Id)).Status);
    }

    [Fact]
    public async Task Cancel_InvoiceOfAnotherOrganization_ReturnsNotFound()
    {
        var created = await CreateEditableInvoiceAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        var response = await CancelAsync(created.Id, client: otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(InvoiceStatus.Pending, (await GetOkAsync(created.Id)).Status);
    }

    [Fact]
    public async Task Cancel_UnknownInvoice_ReturnsNotFound()
    {
        var response = await CancelAsync(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Cancel_SoftDeletedInvoice_ReturnsNotFound()
    {
        var created = await CreateEditableInvoiceAsync();
        await SoftDeleteInvoiceAsync(created.Id);

        var response = await CancelAsync(created.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Cancel_Unauthenticated_ReturnsUnauthorized()
    {
        var response = await CancelAsync(Guid.NewGuid(), client: Factory.CreateClient());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetStatusHistories_ReturnsEveryChangeInOrder()
    {
        var created = await CreateEditableInvoiceAsync();
        await CancelOkAsync(created.Id);

        var histories = await ListStatusHistoriesOkAsync(created.Id);

        Assert.Equal(2, histories.Count);

        Assert.Null(histories[0].OldStatus);
        Assert.Equal(InvoiceStatus.Pending, histories[0].NewStatus);
        Assert.Null(histories[0].Reason);
        Assert.Equal(ActorId, histories[0].ChangedBy);

        Assert.Equal(InvoiceStatus.Pending, histories[1].OldStatus);
        Assert.Equal(InvoiceStatus.Cancelled, histories[1].NewStatus);
        Assert.Equal("Wrong meter reading", histories[1].Reason);
        Assert.Equal(ActorId, histories[1].ChangedBy);
        Assert.True(histories[1].ChangedAt >= histories[0].ChangedAt);
    }

    [Fact]
    public async Task GetStatusHistories_SortsByChangedAtNotInsertOrder()
    {
        var created = await CreateEditableInvoiceAsync();
        var first = (await GetStatusHistoriesAsync(created.Id)).Single();
        var earlier = new InvoiceStatusHistory(
            created.Id, null, InvoiceStatus.Pending, "Imported", changedBy: null, first.ChangedAt.AddMinutes(-5));
        await AddStatusHistoryAsync(earlier);

        var histories = await ListStatusHistoriesOkAsync(created.Id);

        Assert.Equal([earlier.Id, first.Id], histories.Select(h => h.Id));
        Assert.Null(histories[0].ChangedBy);
    }

    [Fact]
    public async Task GetStatusHistories_OnlyReturnsTheRequestedInvoice()
    {
        var created = await CreateEditableInvoiceAsync();
        var other = await CreateOkAsync(Request(created.LeaseId, PreviousMonth));
        await CancelOkAsync(other.Id);

        var histories = await ListStatusHistoriesOkAsync(created.Id);

        Assert.Single(histories);
    }

    [Fact]
    public async Task GetStatusHistories_PlatformStaff_ReturnsOk()
    {
        var created = await CreateEditableInvoiceAsync();
        var staffClient = await Factory.CreatePlatformStaffClientAsync();

        Assert.Single(await ListStatusHistoriesOkAsync(created.Id, staffClient));
    }

    [Fact]
    public async Task GetStatusHistories_OrganizationStaff_ReturnsOk()
    {
        var created = await CreateEditableInvoiceAsync();
        var staffClient = await Factory.CreateOrganizationMemberClientAsync(OrganizationId);

        Assert.Single(await ListStatusHistoriesOkAsync(created.Id, staffClient));
    }

    [Fact]
    public async Task GetStatusHistories_InvoiceOfAnotherOrganization_ReturnsNotFound()
    {
        var created = await CreateEditableInvoiceAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        var response = await ListStatusHistoriesAsync(created.Id, otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetStatusHistories_UnknownInvoice_ReturnsNotFound()
    {
        var response = await ListStatusHistoriesAsync(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetStatusHistories_SoftDeletedInvoice_ReturnsNotFound()
    {
        var created = await CreateEditableInvoiceAsync();
        await SoftDeleteInvoiceAsync(created.Id);

        var response = await ListStatusHistoriesAsync(created.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetStatusHistories_Unauthenticated_ReturnsUnauthorized()
    {
        var response = await ListStatusHistoriesAsync(Guid.NewGuid(), Factory.CreateClient());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
