using System.Net;
using System.Net.Http.Json;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Application.DTOs.Properties;
using BoardingHouse.Application.Jobs;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers.Invoices;

public class GenerateDueInvoicesJobIntegrationTests(PostgresApiFactory factory) : InvoiceIntegrationTestBase(factory)
{
    private static DateOnly DayOfCurrentMonth(int day) => CurrentMonth.AddDays(day - 1);

    private async Task RunGenerateDueInvoicesJobAsync(DateOnly today)
    {
        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<GenerateDueInvoicesJob>().RunAsync(today);
    }

    private async Task UpdateOrganizationSettingsAsync(UpdateOrganizationSettingsRequest request, Guid? organizationId = null)
    {
        var response = await Client.PatchAsJsonAsync(
            $"/api/organizations/{organizationId ?? OrganizationId}/settings", request, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task EnableAutoGenerateInvoicesAsync(Guid? organizationId = null) =>
        UpdateOrganizationSettingsAsync(new UpdateOrganizationSettingsRequest { AutoGenerateInvoices = true }, organizationId);

    private async Task SetPropertyDefaultBillingDayAsync(int day)
    {
        var response = await Client.PatchAsJsonAsync(
            $"/api/properties/{PropertyId}", new UpdatePropertyRequest { DefaultBillingDay = day }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_LeaseWithAMoveOutReading_BillsItTheMonthAfterTheStay()
    {
        await EnableAutoGenerateInvoicesAsync();
        var lease = await CreateLeaseMovedOutLastMonthAsync(billingDay: 1);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(1));

        var invoice = Assert.Single(await GetInvoicesOfLeaseAsync(lease.Id));
        Assert.Equal(BillingMonth.FromFirstDay(CurrentMonth), invoice.BillingMonth);
        Assert.Equal(SentinelActors.System, invoice.CreatedBy);
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_BillingDayReached_CreatesTheInvoiceOnceAsTheSystem()
    {
        await EnableAutoGenerateInvoicesAsync();
        var lease = await CreateActiveLeaseAsync(billingDay: 5);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(5));
        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(5));

        var invoice = Assert.Single(await GetInvoicesOfLeaseAsync(lease.Id));
        Assert.Equal(BillingMonth.FromFirstDay(CurrentMonth), invoice.BillingMonth);
        Assert.Equal(DayOfCurrentMonth(5), invoice.DueDate);
        Assert.Equal(SentinelActors.System, invoice.CreatedBy);
        Assert.Null(Assert.Single(await GetStatusHistoriesAsync(invoice.Id)).ChangedBy);

        // The second run had nothing due, so it recorded no run
        var run = Assert.Single(await GetGenerationRunsAsync());
        Assert.Equal((OrganizationId, (Guid?)null, (Guid?)null, 1), (run.OrganizationId, run.PropertyId, run.TriggeredBy, run.CreatedCount));
        Assert.Empty(run.Skipped);
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_LeaseTerminatedBeforeItsStartDate_IsNotDue()
    {
        await EnableAutoGenerateInvoicesAsync();
        var startDate = Today.AddDays(10);
        var lease = await CreateActiveLeaseAsync(depositAmount: 6_000_000, startDate: startDate, billingDay: 1);
        await TerminateAsync(lease.Id);

        await RunGenerateDueInvoicesJobAsync(startDate);

        Assert.Empty(await GetInvoicesOfLeaseAsync(lease.Id));
        Assert.Empty(await GetGenerationRunsAsync());
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_BeforeTheBillingDay_CreatesNothing()
    {
        await EnableAutoGenerateInvoicesAsync();
        var lease = await CreateActiveLeaseAsync(billingDay: 5);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(4));

        Assert.Equal(0, await CountInvoicesAsync(lease.Id));
        Assert.Empty(await GetGenerationRunsAsync());
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_MissedBillingDay_CatchesUpLaterInTheMonth()
    {
        await EnableAutoGenerateInvoicesAsync();
        var lease = await CreateActiveLeaseAsync(billingDay: 5);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(10));

        var invoice = Assert.Single(await GetInvoicesOfLeaseAsync(lease.Id));
        Assert.Equal(DayOfCurrentMonth(10), invoice.DueDate);
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_AutoGenerateOff_CreatesNothing()
    {
        var lease = await CreateActiveLeaseAsync(billingDay: 5);
        await UpdateOrganizationSettingsAsync(new UpdateOrganizationSettingsRequest { VatRate = 0 });

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(10));

        Assert.Equal(0, await CountInvoicesAsync(lease.Id));
        Assert.Empty(await GetGenerationRunsAsync());
    }

    // Turned on, then off again: the job must read the current value, not "has ever been on"
    [Fact]
    public async Task GenerateDueInvoicesJob_AutoGenerateTurnedOffAgain_CreatesNothing()
    {
        await EnableAutoGenerateInvoicesAsync();
        await UpdateOrganizationSettingsAsync(new UpdateOrganizationSettingsRequest { AutoGenerateInvoices = false });
        var lease = await CreateActiveLeaseAsync(billingDay: 5);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(10));

        Assert.Equal(0, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_OnlyOrganizationsThatOptedIn_AreBilled()
    {
        await EnableAutoGenerateInvoicesAsync();
        var lease = await CreateActiveLeaseAsync(billingDay: 5);
        var otherOrganizationId = await Client.CreateOrganizationAsync("Other Org", ActorId);
        var otherPropertyId = await Client.CreatePropertyAsync(otherOrganizationId, "Other Property");
        var otherLease = await CreateActiveLeaseAsync(roomId: await Client.CreateRoomAsync(otherPropertyId, "101"), billingDay: 5);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(5));

        Assert.Equal(1, await CountInvoicesAsync(lease.Id));
        Assert.Equal(0, await CountInvoicesAsync(otherLease.Id));
    }

    // organization_settings has no soft delete of its own: its query filter follows the organization
    [Fact]
    public async Task GenerateDueInvoicesJob_DeletedOrganization_IsNotBilled()
    {
        await EnableAutoGenerateInvoicesAsync();
        var lease = await CreateActiveLeaseAsync(billingDay: 5);
        using (var scope = Factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var organization = await context.Organizations.SingleAsync(o => o.Id == OrganizationId);
            TestEntities.Set(organization, new { DeletedAt = (DateTimeOffset?)DateTimeOffset.UtcNow, DeletedBy = (Guid?)ActorId });
            await context.SaveChangesAsync();
        }

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(5));

        Assert.Equal(0, await CountInvoicesAsync(lease.Id));
        Assert.Empty(await GetGenerationRunsAsync());
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_PropertyDefaultBillingDay_IsUsedWhenTheLeaseHasNone()
    {
        await EnableAutoGenerateInvoicesAsync();
        await SetPropertyDefaultBillingDayAsync(5);
        var lease = await CreateActiveLeaseAsync();

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(4));
        Assert.Equal(0, await CountInvoicesAsync(lease.Id));

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(5));
        Assert.Equal(1, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_OrganizationDefaultBillingDay_IsUsedWhenThePropertyHasNone()
    {
        await UpdateOrganizationSettingsAsync(new UpdateOrganizationSettingsRequest { AutoGenerateInvoices = true, DefaultBillingDay = 5 });
        var lease = await CreateActiveLeaseAsync();

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(4));
        Assert.Equal(0, await CountInvoicesAsync(lease.Id));

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(5));
        Assert.Equal(1, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_LeaseBillingDay_WinsOverTheDefaults()
    {
        await UpdateOrganizationSettingsAsync(new UpdateOrganizationSettingsRequest { AutoGenerateInvoices = true, DefaultBillingDay = 3 });
        await SetPropertyDefaultBillingDayAsync(4);
        var lease = await CreateActiveLeaseAsync(billingDay: 5);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(4));

        Assert.Equal(0, await CountInvoicesAsync(lease.Id));
    }

    // No billing day anywhere: the day of the start date (here the 1st) is the billing day
    [Fact]
    public async Task GenerateDueInvoicesJob_NoBillingDayAnywhere_UsesTheStartDay()
    {
        await EnableAutoGenerateInvoicesAsync();
        var lease = await CreateActiveLeaseAsync();

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(1));

        Assert.Equal(1, await CountInvoicesAsync(lease.Id));
    }

    // Billing day reached, but the tenants only move in later this month: no invoice before the start date
    [Fact]
    public async Task GenerateDueInvoicesJob_LeaseStartingLaterThisMonth_WaitsForTheStartDate()
    {
        await EnableAutoGenerateInvoicesAsync();
        var lease = await CreateDraftLeaseAsync(
            startDate: DayOfCurrentMonth(20), roomId: await Client.CreateRoomAsync(PropertyId, "102"), billingDay: 5);
        Assert.Equal(HttpStatusCode.OK, (await Client.PostAsync($"/api/leases/{lease.Id}/activate", null)).StatusCode);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(10));
        Assert.Equal(0, await CountInvoicesAsync(lease.Id));

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(20));
        Assert.Equal(1, await CountInvoicesAsync(lease.Id));
    }

    // One run per organization (no property), invoices numbered by property name then room number
    [Fact]
    public async Task GenerateDueInvoicesJob_SeveralProperties_RecordsOneRunAndNumbersByPropertyThenRoom()
    {
        await EnableAutoGenerateInvoicesAsync();
        var mainProperty = await CreateActiveLeaseAsync(billingDay: 5);
        var firstPropertyId = await Client.CreatePropertyAsync(OrganizationId, "A Property");
        var firstProperty = await CreateActiveLeaseAsync(roomId: await Client.CreateRoomAsync(firstPropertyId, "201"), billingDay: 5);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(5));

        var month = BillingMonth.FromFirstDay(CurrentMonth);
        Assert.Equal(Invoice.FormatNumber(month, 1), Assert.Single(await GetInvoicesOfLeaseAsync(firstProperty.Id)).InvoiceNumber);
        Assert.Equal(Invoice.FormatNumber(month, 2), Assert.Single(await GetInvoicesOfLeaseAsync(mainProperty.Id)).InvoiceNumber);
        var run = Assert.Single(await GetGenerationRunsAsync());
        Assert.Equal(((Guid?)null, 2), (run.PropertyId, run.CreatedCount));
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_MissingReading_IsSkippedWithItsReasonAndBilledOnceRecorded()
    {
        await EnableAutoGenerateInvoicesAsync();
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var lease = await CreateActiveLeaseAsync([electricity.Id], billingDay: 5);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(5));

        Assert.Equal(0, await CountInvoicesAsync(lease.Id));
        var skip = Assert.Single(Assert.Single(await GetGenerationRunsAsync()).Skipped);
        Assert.Equal((lease.Id, "101"), (skip.LeaseId, skip.RoomNumber));
        Assert.Equal("missingReading", Assert.Single(skip.Reasons).Code);

        await RecordAsync(electricity.Id, CurrentMonth, previousValue: 100, currentValue: 150);
        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(6));

        Assert.Equal(1, await CountInvoicesAsync(lease.Id));
        Assert.Equal([0, 1], (await GetGenerationRunsAsync()).Select(r => r.CreatedCount));
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_CancelledInvoice_IsGeneratedAgain()
    {
        await EnableAutoGenerateInvoicesAsync();
        var lease = await CreateActiveLeaseAsync(billingDay: 5);
        var invoice = await CreateOkAsync(Request(lease.Id));
        await CancelOkAsync(invoice.Id);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(5));

        Assert.Equal(2, await CountInvoicesAsync(lease.Id));
    }

    // Terminated today (any day of the month): it still stays at least one day, so its billing day still bills it
    [Fact]
    public async Task GenerateDueInvoicesJob_LeaseTerminatedThisMonth_IsStillBilledOnItsBillingDay()
    {
        await EnableAutoGenerateInvoicesAsync();
        var lease = await CreateActiveLeaseAsync(billingDay: 28);
        await TerminateAsync(lease.Id);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(28));

        Assert.Equal(1, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task GenerateDueInvoicesJob_AutoSendOn_SendsWhatItCreatesAsTheSystem()
    {
        await UpdateOrganizationSettingsAsync(
            new UpdateOrganizationSettingsRequest { AutoGenerateInvoices = true, AutoSendInvoices = true });
        var lease = await CreateActiveLeaseAsync(billingDay: 5);

        await RunGenerateDueInvoicesJobAsync(DayOfCurrentMonth(5));

        var invoice = Assert.Single(await GetInvoicesOfLeaseAsync(lease.Id));
        Assert.NotNull(invoice.SentAt);
        var notifications = await Factory.ListNotificationsAsync();
        Assert.Equal(2, notifications.Count);
        Assert.All(notifications, n => Assert.Equal((Guid?)invoice.Id, n.EntityId));
        using var scope = Factory.Services.CreateScope();
        var reminders = await scope.ServiceProvider.GetRequiredService<AppDbContext>().InvoiceReminders.ToListAsync();
        Assert.All(reminders, r => Assert.Equal(SentinelActors.System, r.CreatedBy));
    }

    [Fact]
    public async Task CreateInvoice_AutoSendOn_ReturnsItSent()
    {
        await UpdateOrganizationSettingsAsync(new UpdateOrganizationSettingsRequest { AutoSendInvoices = true });

        Assert.NotNull((await CreateEditableInvoiceAsync()).SentAt);
    }

    [Fact]
    public async Task CreateInvoice_AutoSendOnButNobodyCanReceive_IsCreatedUnsent()
    {
        await UpdateOrganizationSettingsAsync(new UpdateOrganizationSettingsRequest { AutoSendInvoices = true });
        var lease = await CreateActiveLeaseAsync();
        await UpdateUserAsync(await GetRepresentativeIdAsync(lease.Id), new { IsActive = false });

        Assert.Null((await CreateOkAsync(Request(lease.Id))).SentAt);
    }
}
