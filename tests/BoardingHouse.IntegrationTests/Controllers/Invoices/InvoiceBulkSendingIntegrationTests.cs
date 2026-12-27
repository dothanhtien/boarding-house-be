using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers.Invoices;

public class InvoiceBulkSendingIntegrationTests(PostgresApiFactory factory) : InvoiceIntegrationTestBase(factory)
{
    private Task<HttpResponseMessage> SendAllAsync(DateOnly? month, HttpClient? client = null) =>
        (client ?? Client).PostAsJsonAsync(
            $"/api/properties/{PropertyId}/invoices/send", new SendInvoicesRequest { BillingMonth = month }, JsonOptions);

    private async Task<SendInvoicesResponse> SendAllOkAsync()
    {
        var response = await SendAllAsync(CurrentMonth);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<SendInvoicesResponse>(response);
    }

    private async Task<InvoiceDetailResponse> CreateInvoiceInNewRoomAsync(string roomNumber)
    {
        var roomId = await Client.CreateRoomAsync(PropertyId, roomNumber);
        return await CreateOkAsync(Request((await CreateActiveLeaseAsync(roomId: roomId)).Id));
    }

    private async Task DeleteRoomOfLeaseAsync(Guid leaseId)
    {
        using var scope = Factory.Services.CreateScope();
        var roomId = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Leases
            .Where(l => l.Id == leaseId)
            .Select(l => l.RoomId)
            .SingleAsync();
        (await Client.DeleteAsync($"/api/rooms/{roomId}")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task SendForProperty_SendsWhatWaits_AndSkipsWhatNobodyCanReceive()
    {
        var first = await CreateInvoiceInNewRoomAsync("201");
        var second = await CreateInvoiceInNewRoomAsync("202");
        var unreachable = await CreateInvoiceInNewRoomAsync("203");
        await UpdateUserAsync(await GetRepresentativeIdAsync(unreachable.LeaseId), new { IsActive = false });
        var cancelled = await CreateInvoiceInNewRoomAsync("204");
        await CancelOkAsync(cancelled.Id);

        Assert.Equal(new SendInvoicesResponse(SentCount: 2, SkippedCount: 1, FailedCount: 0), await SendAllOkAsync());
        Assert.Equal(new SendInvoicesResponse(SentCount: 0, SkippedCount: 1, FailedCount: 0), await SendAllOkAsync());

        Assert.NotNull((await GetOkAsync(first.Id)).SentAt);
        Assert.NotNull((await GetOkAsync(second.Id)).SentAt);
        Assert.Null((await GetOkAsync(unreachable.Id)).SentAt);
    }

    [Fact]
    public async Task SendForProperty_InParallel_SendsEachInvoiceOnce()
    {
        foreach (var roomNumber in new[] { "201", "202", "203" })
        {
            await CreateInvoiceInNewRoomAsync(roomNumber);
        }

        var results = await Task.WhenAll(SendAllOkAsync(), SendAllOkAsync(), SendAllOkAsync());

        Assert.Equal(3, results.Sum(r => r.SentCount));
        Assert.Equal(0, results.Sum(r => r.FailedCount));
        using var scope = Factory.Services.CreateScope();
        var reminders = await scope.ServiceProvider.GetRequiredService<AppDbContext>().InvoiceReminders.AsNoTracking().ToListAsync();
        Assert.Equal(6, reminders.Count);
        Assert.Equal(6, reminders.DistinctBy(r => (r.InvoiceId, r.Channel)).Count());
    }

    [Fact]
    public async Task SendForProperty_RoomDeletedSince_StillSendsItsInvoice()
    {
        var invoice = await CreateInvoiceInNewRoomAsync("201");
        await TerminateAsync(invoice.LeaseId);
        await DeleteRoomOfLeaseAsync(invoice.LeaseId);

        Assert.Equal(new SendInvoicesResponse(SentCount: 1, SkippedCount: 0, FailedCount: 0), await SendAllOkAsync());
    }

    [Fact]
    public async Task SendForProperty_WithoutMonth_Returns400() =>
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAllAsync(month: null)).StatusCode);

    [Fact]
    public async Task SendForProperty_OtherOrganization_Returns404()
    {
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await SendAllAsync(CurrentMonth, otherClient)).StatusCode);
    }
}
