using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers.Invoices;

public class RemindUpcomingInvoicesJobIntegrationTests(PostgresApiFactory factory) : InvoiceIntegrationTestBase(factory)
{
    private async Task RunJobAsync(DateOnly today)
    {
        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<RemindUpcomingInvoicesJob>().RunAsync(today);
    }

    private async Task SetReminderDaysAsync(int? days)
    {
        var response = await Client.PatchAsJsonAsync(
            $"/api/organizations/{OrganizationId}/settings",
            new UpdateOrganizationSettingsRequest { InvoiceReminderDaysBefore = days },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // Due in 10 days
    private async Task<InvoiceDetailResponse> CreateInvoiceAsync(bool send = true)
    {
        var invoice = await CreateEditableInvoiceAsync();
        await SetDueDateAsync(invoice.Id, Today.AddDays(10));
        if (send)
        {
            Assert.Equal(HttpStatusCode.OK, (await Client.PostAsync($"/api/invoices/{invoice.Id}/send", null)).StatusCode);
        }

        return invoice;
    }

    private async Task<int> CountSystemRemindersAsync()
    {
        using var scope = Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().InvoiceReminders
            .Where(r => r.CreatedBy == SentinelActors.System)
            .Select(r => r.CreatedAt)
            .Distinct()
            .CountAsync();
    }

    [Theory]
    [InlineData(6, 0)]
    [InlineData(7, 1)]
    [InlineData(9, 1)]
    [InlineData(10, 1)]
    [InlineData(11, 0)]
    public async Task Run_RemindsFromTheConfiguredDayUntilTheDueDate(int daysFromNow, int expected)
    {
        await SetReminderDaysAsync(3);
        await CreateInvoiceAsync();

        await RunJobAsync(Today.AddDays(daysFromNow));

        Assert.Equal(expected, await CountSystemRemindersAsync());
    }

    [Fact]
    public async Task Run_Again_DoesNotRemindTwice()
    {
        // Sent before the window opened, which it did 5 days ago
        await SetReminderDaysAsync(15);
        var invoice = await CreateInvoiceAsync();
        await MoveSendsBackAsync(invoice.Id, days: 20);

        await RunJobAsync(Today);
        await RunJobAsync(Today);
        await RunJobAsync(Today.AddDays(1));

        Assert.Equal(1, await CountSystemRemindersAsync());
    }

    [Fact]
    public async Task Run_SentInsideTheWindow_NeedsNoReminder()
    {
        await SetReminderDaysAsync(15);
        await CreateInvoiceAsync();

        await RunJobAsync(Today);

        Assert.Equal(0, await CountSystemRemindersAsync());
    }

    [Fact]
    public async Task Run_LeavesUnsentSettledAndUnconfiguredInvoicesAlone()
    {
        var invoice = await CreateInvoiceAsync(send: false);
        await SetReminderDaysAsync(3);
        await RunJobAsync(Today.AddDays(8));
        Assert.Null((await GetOkAsync(invoice.Id)).SentAt);

        Assert.Equal(HttpStatusCode.OK, (await Client.PostAsync($"/api/invoices/{invoice.Id}/send", null)).StatusCode);
        await SetInvoiceStateAsync(invoice.Id, InvoiceStatus.Paid, invoice.TotalAmount);
        await RunJobAsync(Today.AddDays(8));

        await SetInvoiceStateAsync(invoice.Id, InvoiceStatus.Pending);
        await SetReminderDaysAsync(null);
        await RunJobAsync(Today.AddDays(8));

        Assert.Equal(0, await CountSystemRemindersAsync());
    }

    private async Task MoveSendsBackAsync(Guid invoiceId, int days)
    {
        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().InvoiceReminders
            .Where(r => r.InvoiceId == invoiceId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.CreatedAt, r => r.CreatedAt.AddDays(-days)));
    }
}
