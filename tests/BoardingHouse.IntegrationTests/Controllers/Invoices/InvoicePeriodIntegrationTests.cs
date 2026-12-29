using System.Net;
using System.Net.Http.Json;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Domain.Common;
using BoardingHouse.Infrastructure.Persistence;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers.Invoices;

public class InvoicePeriodIntegrationTests(PostgresApiFactory factory) : InvoiceIntegrationTestBase(factory)
{
    // The 16th of last month
    private static DateOnly Start => PreviousMonth.AddDays(15);

    private static DateOnly DayOfCurrentMonth(int day) => CurrentMonth.AddDays(day - 1);

    private async Task SetAutoGenerateAsync(bool autoGenerate)
    {
        var response = await Client.PatchAsJsonAsync(
            $"/api/organizations/{OrganizationId}/settings",
            new UpdateOrganizationSettingsRequest { AutoGenerateInvoices = autoGenerate },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<LeaseResponse> ActivateLeaseAsync(DateOnly startDate, DateOnly? endDate = null)
    {
        var lease = await CreateDraftLeaseAsync(startDate: startDate);
        Assert.Equal(HttpStatusCode.OK, (await Client.PostAsync($"/api/leases/{lease.Id}/activate", null)).StatusCode);

        if (endDate is not null)
        {
            // After activating: a lease whose end date has passed cannot be activated, and the day the tests run varies
            using var scope = Factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Leases
                .Where(l => l.Id == lease.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.EndDate, endDate));
        }

        return lease;
    }

    private async Task RunDailyJobAsync(DateOnly today)
    {
        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<GenerateDueInvoicesJob>().RunAsync(today);
    }

    private async Task<List<(BillingMonth Month, DateOnly DueDate, decimal Total)>> InvoicesAsync(Guid leaseId) =>
        (await GetInvoicesOfLeaseAsync(leaseId))
            .OrderBy(i => i.BillingMonth.FirstDay)
            .Select(i => (i.BillingMonth, i.DueDate, i.TotalAmount))
            .ToList();

    [Fact]
    public async Task Activate_RenewalInsideAPeriodTheOldLeaseWasInvoicedFor_Returns409UntilThatInvoiceIsCancelled()
    {
        // The period of today is invoiced, then the lease is closed as if the tenant had left the day before it started
        var start = Today.AddMonths(-1);
        var periodStart = BillingPeriod.Containing(Today, start).From;
        var lease = await ActivateLeaseAsync(start);
        var invoice = await CreateOkAsync(Request(lease.Id, BillingMonth.Of(periodStart).FirstDay));
        var terminate = await Client.PostAsJsonAsync(
            $"/api/leases/{lease.Id}/terminate",
            new TerminateLeaseRequest { Reason = "New rent", LeftDate = periodStart.AddDays(-1) },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, terminate.StatusCode);
        var renewal = await CreateDraftLeaseAsync(startDate: periodStart, previousLeaseId: lease.Id);

        var refused = await Client.PostAsync($"/api/leases/{renewal.Id}/activate", null);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains(invoice.InvoiceNumber, await refused.Content.ReadAsStringAsync());

        var cancel = await Client.PostAsJsonAsync(
            $"/api/invoices/{invoice.Id}/cancel", new CancelInvoiceRequest { Reason = "Renewed" }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client.PostAsync($"/api/leases/{renewal.Id}/activate", null)).StatusCode);
    }

    [Fact]
    public async Task DailyJob_BillsAWholeMonthOnTheMoveInDayOfEveryMonth()
    {
        await SetAutoGenerateAsync(true);
        var lease = await ActivateLeaseAsync(Start);

        await RunDailyJobAsync(Start);
        await RunDailyJobAsync(DayOfCurrentMonth(5));
        await RunDailyJobAsync(DayOfCurrentMonth(15));
        Assert.Equal([(BillingMonth.Of(Start), Start, 3_000_000m)], await InvoicesAsync(lease.Id));

        await RunDailyJobAsync(DayOfCurrentMonth(16));

        Assert.Equal(
            [
                (BillingMonth.Of(Start), Start, 3_000_000m),
                (BillingMonth.Of(CurrentMonth), DayOfCurrentMonth(16), 3_000_000m)
            ],
            await InvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task Activate_AutoGenerateOn_CreatesTheFirstInvoiceRightAwayAndOnlyOnce()
    {
        await SetAutoGenerateAsync(true);
        var lease = await ActivateLeaseAsync(Today);

        await Factory.RunBackgroundJobsAsync();
        Assert.Equal([(BillingMonth.Of(Today), Today, 3_000_000m)], await InvoicesAsync(lease.Id));
        var invoiceId = Assert.Single(await GetInvoicesOfLeaseAsync(lease.Id)).Id;

        await RunDailyJobAsync(Today);

        Assert.Equal(invoiceId, Assert.Single(await GetInvoicesOfLeaseAsync(lease.Id)).Id);
    }

    [Fact]
    public async Task Activate_AutoGenerateOff_CreatesNoInvoice()
    {
        await SetAutoGenerateAsync(false);
        var lease = await ActivateLeaseAsync(Today);

        await Factory.RunBackgroundJobsAsync();

        Assert.Empty(await InvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task Activate_LeaseStartingLater_WaitsForTheStartDate()
    {
        await SetAutoGenerateAsync(true);
        var lease = await ActivateLeaseAsync(Today.AddDays(3));

        await Factory.RunBackgroundJobsAsync();
        Assert.Empty(await InvoicesAsync(lease.Id));

        await RunDailyJobAsync(Today.AddDays(3));
        Assert.Equal(
            [(BillingMonth.Of(Today.AddDays(3)), Today.AddDays(3), 3_000_000m)], await InvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task DailyJob_MissedMoveInDay_CatchesUpUntilTheNextPeriodStarts()
    {
        await SetAutoGenerateAsync(true);
        var lease = await ActivateLeaseAsync(Start);

        await RunDailyJobAsync(DayOfCurrentMonth(15));

        Assert.Equal(
            [(BillingMonth.Of(Start), DayOfCurrentMonth(15), 3_000_000m)], await InvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task DailyJob_LeaseEndingBeforeThePeriod_IsNotDue()
    {
        await SetAutoGenerateAsync(true);
        await ActivateLeaseAsync(Start, endDate: DayOfCurrentMonth(10));

        await RunDailyJobAsync(DayOfCurrentMonth(16));

        Assert.Empty(await GetGenerationRunsAsync());
    }

    [Fact]
    public async Task DailyJob_LeaseEndingOnTheFirstDayOfThePeriod_IsBilledAsAWholeMonth()
    {
        await SetAutoGenerateAsync(true);
        var lease = await ActivateLeaseAsync(Start, endDate: DayOfCurrentMonth(16));

        await RunDailyJobAsync(DayOfCurrentMonth(16));

        Assert.Equal(
            [(BillingMonth.Of(CurrentMonth), DayOfCurrentMonth(16), 3_000_000m)], await InvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task GenerateForProperty_LeaseTerminatedBeforeThePeriod_IsLeftOut()
    {
        await SetAutoGenerateAsync(false);
        var lease = await ActivateLeaseAsync(Start);
        var terminate = await Client.PostAsJsonAsync(
            $"/api/leases/{lease.Id}/terminate",
            new TerminateLeaseRequest { Reason = "Moving out", LeftDate = CurrentMonth.AddDays(-1) },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, terminate.StatusCode);

        var response = await Client.PostAsJsonAsync(
            $"/api/properties/{PropertyId}/invoices/generate",
            new GenerateInvoicesRequest { BillingMonth = CurrentMonth },
            JsonOptions);

        var run = await ReadDataAsync<InvoiceGenerationRunResponse>(response);
        Assert.Equal((0, 0), (run.CreatedCount, run.SkippedCount));
    }
}
