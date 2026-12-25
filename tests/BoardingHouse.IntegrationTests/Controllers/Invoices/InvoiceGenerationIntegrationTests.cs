using System.Net;
using System.Net.Http.Json;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.DTOs.UtilityReadings;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers.Invoices;

public class InvoiceGenerationIntegrationTests(PostgresApiFactory factory) : InvoiceIntegrationTestBase(factory)
{
    private Task<HttpResponseMessage> GenerateForPropertyAsync(
        Guid propertyId, DateOnly? billingMonth = null, HttpClient? client = null) =>
        (client ?? Client).PostAsJsonAsync(
            $"/api/properties/{propertyId}/invoices/generate",
            new GenerateInvoicesRequest { BillingMonth = billingMonth ?? CurrentMonth },
            JsonOptions);

    private async Task<InvoiceGenerationRunResponse> GenerateForPropertyOkAsync(DateOnly? billingMonth = null)
    {
        var response = await GenerateForPropertyAsync(PropertyId, billingMonth);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<InvoiceGenerationRunResponse>(response);
    }

    private async Task<PagedResult<InvoiceGenerationRunResponse>> ListGenerationRunsOkAsync(
        string queryString = "", HttpClient? client = null)
    {
        var response = await (client ?? Client).GetAsync($"/api/invoice-generation-runs{queryString}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<PagedResult<InvoiceGenerationRunResponse>>(response);
    }

    // A daily-job run (no property, no actor), written directly
    private async Task<Guid> InsertJobRunAsync(Guid organizationId, DateOnly billingMonth)
    {
        using var scope = Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var startedAt = DateTimeOffset.UtcNow;
        var run = InvoiceGenerationRun.Record(
            organizationId, propertyId: null, BillingMonth.FromFirstDay(billingMonth), triggeredBy: null,
            startedAt, startedAt, createdCount: 0, []);
        context.InvoiceGenerationRuns.Add(run);
        await context.SaveChangesAsync();
        return run.Id;
    }

    // Room 101 pays electricity but has no reading this month; rooms 102 and 103 pay rent only
    private async Task<(LeaseResponse MissingReading, LeaseResponse Room102, LeaseResponse Room103)> CreateThreeLeasesAsync()
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var missingReading = await CreateActiveLeaseAsync([electricity.Id]);
        var room102 = await CreateActiveLeaseAsync(roomId: await Client.CreateRoomAsync(PropertyId, "102"));
        var room103 = await CreateActiveLeaseAsync(roomId: await Client.CreateRoomAsync(PropertyId, "103"));
        return (missingReading, room102, room103);
    }

    [Fact]
    public async Task GenerateForProperty_BillsEveryLeaseAndReportsTheOnesThatCannotBeBilled()
    {
        var (missingReading, room102, room103) = await CreateThreeLeasesAsync();

        var run = await GenerateForPropertyOkAsync();

        Assert.Equal((OrganizationId, PropertyId, CurrentMonth), (run.OrganizationId, run.PropertyId, run.BillingMonth));
        Assert.Equal(ActorId, run.TriggeredBy);
        Assert.Equal((2, 1), (run.CreatedCount, run.SkippedCount));
        var skip = Assert.Single(run.Skipped);
        Assert.Equal((missingReading.Id, missingReading.LeaseCode, "101"), (skip.LeaseId, skip.LeaseCode, skip.RoomNumber));
        var reason = Assert.Single(skip.Reasons);
        Assert.Equal("missingReading", reason.Code);
        Assert.Contains("Electricity", reason.Message);

        Assert.Equal(0, await CountInvoicesAsync(missingReading.Id));
        Assert.Equal(1, await CountInvoicesAsync(room102.Id));
        Assert.Equal(1, await CountInvoicesAsync(room103.Id));
    }

    [Fact]
    public async Task GenerateForProperty_RecordsTheRunWithTheActor()
    {
        await CreateThreeLeasesAsync();

        var response = await GenerateForPropertyOkAsync();

        var saved = Assert.Single(await GetGenerationRunsAsync());
        Assert.Equal(response.Id, saved.Id);
        Assert.Equal((PropertyId, (Guid?)ActorId, 2), (saved.PropertyId, saved.TriggeredBy, saved.CreatedCount));
        Assert.Equal("missingReading", Assert.Single(Assert.Single(saved.Skipped).Reasons).Code);
    }

    // The skipped lease is reported again on every call until it can be billed; billed leases are never duplicated
    [Fact]
    public async Task GenerateForProperty_CalledAgain_ReportsTheSkippedLeaseAgainWithoutDuplicates()
    {
        var (missingReading, room102, _) = await CreateThreeLeasesAsync();
        await GenerateForPropertyOkAsync();

        var second = await GenerateForPropertyOkAsync();

        Assert.Equal((0, 1), (second.CreatedCount, second.SkippedCount));
        Assert.Equal(missingReading.Id, Assert.Single(second.Skipped).LeaseId);
        Assert.Equal(1, await CountInvoicesAsync(room102.Id));
        Assert.Equal(2, (await GetGenerationRunsAsync()).Count);
    }

    [Fact]
    public async Task GenerateForProperty_NumbersTheInvoicesInRoomOrderAsTheActor()
    {
        var room102 = await CreateActiveLeaseAsync(roomId: await Client.CreateRoomAsync(PropertyId, "102"));
        var room101 = await CreateActiveLeaseAsync();

        await GenerateForPropertyOkAsync();

        var month = BillingMonth.FromFirstDay(CurrentMonth);
        var first = Assert.Single(await GetInvoicesOfLeaseAsync(room101.Id));
        var second = Assert.Single(await GetInvoicesOfLeaseAsync(room102.Id));
        Assert.Equal(Invoice.FormatNumber(month, 1), first.InvoiceNumber);
        Assert.Equal(Invoice.FormatNumber(month, 2), second.InvoiceNumber);
        Assert.Equal(ActorId, first.CreatedBy);
        Assert.Equal(ActorId, (await GetLastStatusHistoryAsync(first.Id)).ChangedBy);
    }

    [Fact]
    public async Task GenerateForProperty_AlreadyInvoicedLease_IsLeftOut()
    {
        var lease = await CreateActiveLeaseAsync();
        await CreateOkAsync(Request(lease.Id));

        var run = await GenerateForPropertyOkAsync();

        Assert.Equal((0, 0), (run.CreatedCount, run.SkippedCount));
        Assert.Equal(1, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task GenerateForProperty_CancelledInvoice_IsGeneratedAgain()
    {
        var lease = await CreateActiveLeaseAsync();
        var invoice = await CreateOkAsync(Request(lease.Id));
        await CancelOkAsync(invoice.Id);

        var run = await GenerateForPropertyOkAsync();

        Assert.Equal(1, run.CreatedCount);
        Assert.Equal(2, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task GenerateForProperty_PreviousMonth_BillsIt()
    {
        var lease = await CreateActiveLeaseAsync();

        var run = await GenerateForPropertyOkAsync(PreviousMonth);

        Assert.Equal((PreviousMonth, 1), (run.BillingMonth, run.CreatedCount));
        Assert.Equal(BillingMonth.FromFirstDay(PreviousMonth), Assert.Single(await GetInvoicesOfLeaseAsync(lease.Id)).BillingMonth);
    }

    [Fact]
    public async Task GenerateForProperty_LeaseTerminatedThisMonth_IsBilledForItsDays()
    {
        var lease = await CreateActiveLeaseAsync();
        await TerminateAsync(lease.Id);

        var run = await GenerateForPropertyOkAsync();

        Assert.Equal(1, run.CreatedCount);
        var invoice = Assert.Single(await GetInvoicesOfLeaseAsync(lease.Id));
        Assert.Equal(BillingMonth.FromFirstDay(CurrentMonth), invoice.BillingMonth);
    }

    // Terminated this month, but the tenants left last month: LastDayOfStay comes from LeftDate, not TerminatedAt
    [Fact]
    public async Task GenerateForProperty_TenantsLeftLastMonth_BillsLastMonthOnly()
    {
        var lease = await CreateActiveLeaseAsync();
        var terminateResponse = await Client.PostAsJsonAsync(
            $"/api/leases/{lease.Id}/terminate",
            new TerminateLeaseRequest { Reason = "Moving out", LeftDate = CurrentMonth.AddDays(-1) },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, terminateResponse.StatusCode);

        var current = await GenerateForPropertyOkAsync();
        var previous = await GenerateForPropertyOkAsync(PreviousMonth);

        Assert.Equal((0, 0), (current.CreatedCount, current.SkippedCount));
        Assert.Equal(1, previous.CreatedCount);
        Assert.Equal(BillingMonth.FromFirstDay(PreviousMonth), Assert.Single(await GetInvoicesOfLeaseAsync(lease.Id)).BillingMonth);
    }

    [Fact]
    public async Task GenerateForProperty_TenantsLeftLastMonthWithAMoveOutReading_BillsItTheMonthAfter()
    {
        var lease = await CreateLeaseMovedOutLastMonthAsync();

        var run = await GenerateForPropertyOkAsync();
        var monthAfter = await GenerateForPropertyOkAsync(CurrentMonth.AddMonths(1));

        Assert.Equal(1, run.CreatedCount);
        Assert.Equal(BillingMonth.FromFirstDay(CurrentMonth), Assert.Single(await GetInvoicesOfLeaseAsync(lease.Id)).BillingMonth);
        // Its only reading is on that invoice: nothing is left for the month after
        Assert.Equal((0, 0), (monthAfter.CreatedCount, monthAfter.SkippedCount));
    }

    [Fact]
    public async Task GenerateForProperty_TenantsLeftLastMonthWithAPeriodicFinalReading_BillsItTheMonthAfter()
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var lease = await CreateActiveLeaseAsync([electricity.Id]);
        var terminate = await Client.PostAsJsonAsync(
            $"/api/leases/{lease.Id}/terminate",
            new TerminateLeaseRequest { Reason = "Moving out", LeftDate = CurrentMonth.AddDays(-1) },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, terminate.StatusCode);
        var reading = await Client.PostAsJsonAsync($"/api/rooms/{RoomId}/utility-readings", new RecordRoomUtilityReadingsRequest
        {
            Type = UtilityReadingType.Periodic,
            ReadingMonth = CurrentMonth,
            ReadOn = Today,
            Items = [new RecordRoomUtilityReadingItemRequest { ServiceId = electricity.Id, PreviousValue = 100, CurrentValue = 130 }]
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, reading.StatusCode);

        var run = await GenerateForPropertyOkAsync();

        Assert.Equal(1, run.CreatedCount);
        var invoice = Assert.Single(await GetInvoicesOfLeaseAsync(lease.Id));
        Assert.Equal(BillingMonth.FromFirstDay(CurrentMonth), invoice.BillingMonth);
    }

    [Fact]
    public async Task GenerateForProperty_MonthAfterTheLeaseEnded_DoesNotBillIt()
    {
        var lease = await CreateActiveLeaseAsync();
        await TerminateAsync(lease.Id);

        var run = await GenerateForPropertyOkAsync(CurrentMonth.AddMonths(1));

        Assert.Equal((0, 0), (run.CreatedCount, run.SkippedCount));
        Assert.Equal(0, await CountInvoicesAsync(lease.Id));
    }

    // Still ACTIVE (expire-leases has not run yet) but EndDate is in the previous month. The API refuses to activate a
    // lease that already ended, so the EndDate is moved back in the database
    [Fact]
    public async Task GenerateForProperty_LeaseEndedLastMonthButNotExpiredYet_IsNotBilled()
    {
        var lease = await CreateActiveLeaseAsync();
        using (var scope = Factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await context.Leases.SingleAsync(l => l.Id == lease.Id);
            TestEntities.Set(entity, new { EndDate = (DateOnly?)CurrentMonth.AddDays(-1) });
            await context.SaveChangesAsync();
        }

        var run = await GenerateForPropertyOkAsync();

        Assert.Equal((0, 0), (run.CreatedCount, run.SkippedCount));
        Assert.Equal(0, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task GenerateForProperty_LeaseStartingNextMonth_IsNotBilledThisMonth()
    {
        var lease = await CreateDraftLeaseAsync(startDate: CurrentMonth.AddMonths(1));
        var activateResponse = await Client.PostAsync($"/api/leases/{lease.Id}/activate", null);
        Assert.Equal(HttpStatusCode.OK, activateResponse.StatusCode);

        var run = await GenerateForPropertyOkAsync();

        Assert.Equal((0, 0), (run.CreatedCount, run.SkippedCount));
        Assert.Equal(0, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task GenerateForProperty_DraftLease_IsNotBilled()
    {
        var lease = await CreateDraftLeaseAsync();

        var run = await GenerateForPropertyOkAsync();

        Assert.Equal((0, 0), (run.CreatedCount, run.SkippedCount));
        Assert.Equal(0, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task GenerateForProperty_LeaseOfAnotherProperty_IsNotBilled()
    {
        var otherPropertyId = await Client.CreatePropertyAsync(OrganizationId, "Other Property");
        var otherLease = await CreateActiveLeaseAsync(roomId: await Client.CreateRoomAsync(otherPropertyId, "201"));

        var run = await GenerateForPropertyOkAsync();

        Assert.Equal(0, run.CreatedCount);
        Assert.Equal(0, await CountInvoicesAsync(otherLease.Id));
    }

    [Fact]
    public async Task GenerateForProperty_NoLeases_StillRecordsTheRun()
    {
        var run = await GenerateForPropertyOkAsync();

        Assert.Equal((0, 0), (run.CreatedCount, run.SkippedCount));
        Assert.Single(await GetGenerationRunsAsync());
    }

    [Fact]
    public async Task GenerateForProperty_UnknownProperty_ReturnsNotFound()
    {
        var response = await GenerateForPropertyAsync(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GenerateForProperty_PropertyOfAnotherOrganization_ReturnsNotFound()
    {
        await CreateActiveLeaseAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        var response = await GenerateForPropertyAsync(PropertyId, client: otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await GetGenerationRunsAsync());
    }

    [Fact]
    public async Task GenerateForProperty_OrganizationStaff_ReturnsOk()
    {
        await CreateActiveLeaseAsync();
        var staffClient = await Factory.CreateOrganizationMemberClientAsync(OrganizationId);

        var response = await GenerateForPropertyAsync(PropertyId, client: staffClient);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, (await ReadDataAsync<InvoiceGenerationRunResponse>(response)).CreatedCount);
    }

    [Fact]
    public async Task GenerateForProperty_WithoutInvoiceCreatePermission_ReturnsForbidden()
    {
        var platformStaffClient = await Factory.CreatePlatformStaffClientAsync();

        var response = await GenerateForPropertyAsync(PropertyId, client: platformStaffClient);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GenerateForProperty_WithoutAuthentication_ReturnsUnauthorized()
    {
        var response = await GenerateForPropertyAsync(PropertyId, client: Factory.CreateClient());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GenerateForProperty_BillingMonthNotFirstDay_ReturnsBadRequest()
    {
        var response = await GenerateForPropertyAsync(PropertyId, CurrentMonth.AddDays(1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadErrorsAsync(response)).TryGetProperty("billingMonth", out _));
    }

    [Fact]
    public async Task GenerateForProperty_BillingMonthTwoMonthsAhead_ReturnsBadRequestWithoutARun()
    {
        var response = await GenerateForPropertyAsync(PropertyId, CurrentMonth.AddMonths(2));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadErrorsAsync(response)).TryGetProperty("billingMonth", out _));
        Assert.Empty(await GetGenerationRunsAsync());
    }

    [Fact]
    public async Task GenerateForProperty_WithoutBillingMonth_ReturnsBadRequest()
    {
        var response = await Client.PostAsJsonAsync(
            $"/api/properties/{PropertyId}/invoices/generate", new GenerateInvoicesRequest(), JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadErrorsAsync(response)).TryGetProperty("billingMonth", out _));
    }

    [Fact]
    public async Task ListGenerationRuns_ReturnsTheRunsOfTheOrganizationNewestFirstWithTheirSkips()
    {
        await CreateThreeLeasesAsync();
        var first = await GenerateForPropertyOkAsync();
        var second = await GenerateForPropertyOkAsync();

        var runs = await ListGenerationRunsOkAsync($"?organizationId={OrganizationId}");

        Assert.Equal([second.Id, first.Id], runs.Items.Select(r => r.Id));
        Assert.Equal((2, 0), (first.CreatedCount, second.CreatedCount));
        Assert.All(runs.Items, r => Assert.Equal("missingReading", Assert.Single(Assert.Single(r.Skipped).Reasons).Code));
    }

    [Fact]
    public async Task ListGenerationRuns_FilterByBillingMonthAndProperty_ReturnsOnlyThoseRuns()
    {
        await GenerateForPropertyOkAsync();
        var nextMonth = await GenerateForPropertyOkAsync(CurrentMonth.AddMonths(1));
        var otherPropertyId = await Client.CreatePropertyAsync(OrganizationId, "Other Property");
        Assert.Equal(HttpStatusCode.OK, (await GenerateForPropertyAsync(otherPropertyId, CurrentMonth.AddMonths(1))).StatusCode);

        var runs = await ListGenerationRunsOkAsync(
            $"?organizationId={OrganizationId}&propertyId={PropertyId}&billingMonth={CurrentMonth.AddMonths(1):yyyy-MM-dd}");

        Assert.Equal(nextMonth.Id, Assert.Single(runs.Items).Id);
    }

    // Job runs have no property: they are listed with the organization and left out by a property filter
    [Fact]
    public async Task ListGenerationRuns_JobRun_IsListedWithoutPropertyAndExcludedByThePropertyFilter()
    {
        var manual = await GenerateForPropertyOkAsync();
        var jobRunId = await InsertJobRunAsync(OrganizationId, CurrentMonth);

        var all = await ListGenerationRunsOkAsync($"?organizationId={OrganizationId}");
        var ofProperty = await ListGenerationRunsOkAsync($"?organizationId={OrganizationId}&propertyId={PropertyId}");

        var jobRun = Assert.Single(all.Items, r => r.Id == jobRunId);
        Assert.Equal((null, null), (jobRun.PropertyId, jobRun.TriggeredBy));
        Assert.Equal(2, all.TotalItems);
        Assert.Equal(manual.Id, Assert.Single(ofProperty.Items).Id);
    }

    [Fact]
    public async Task ListGenerationRuns_Paging_ReturnsThePageAndTheTotal()
    {
        await GenerateForPropertyOkAsync();
        await GenerateForPropertyOkAsync();
        var newest = await GenerateForPropertyOkAsync();

        var runs = await ListGenerationRunsOkAsync($"?organizationId={OrganizationId}&page=1&pageSize=1");

        Assert.Equal((1, 1, 3), (runs.Page, runs.PageSize, runs.TotalItems));
        Assert.Equal(newest.Id, Assert.Single(runs.Items).Id);
    }

    [Fact]
    public async Task ListGenerationRuns_OrganizationHeader_IsUsedWhenTheQueryHasNoOrganization()
    {
        await GenerateForPropertyOkAsync();
        var otherOrganizationId = await Client.CreateOrganizationAsync("Other Org", ActorId);
        var otherPropertyId = await Client.CreatePropertyAsync(otherOrganizationId, "Other Property");
        Assert.Equal(HttpStatusCode.OK, (await GenerateForPropertyAsync(otherPropertyId)).StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/invoice-generation-runs");
        request.Headers.Add("X-Organization-Id", otherOrganizationId.ToString());
        var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var runs = await ReadDataAsync<PagedResult<InvoiceGenerationRunResponse>>(response);
        Assert.Equal(otherOrganizationId, Assert.Single(runs.Items).OrganizationId);
    }

    [Fact]
    public async Task ListGenerationRuns_OrganizationNotInScope_ReturnsNotFound()
    {
        await GenerateForPropertyOkAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        var response = await otherClient.GetAsync($"/api/invoice-generation-runs?organizationId={OrganizationId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ListGenerationRuns_MemberWithoutOrganization_SeesOnlyItsOrganizations()
    {
        await GenerateForPropertyOkAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        var runs = await ListGenerationRunsOkAsync(client: otherClient);

        Assert.Empty(runs.Items);
    }

    [Fact]
    public async Task ListGenerationRuns_OrganizationStaff_SeesTheRunsOfItsOrganization()
    {
        var run = await GenerateForPropertyOkAsync();
        var staffClient = await Factory.CreateOrganizationMemberClientAsync(OrganizationId);

        var runs = await ListGenerationRunsOkAsync(client: staffClient);

        Assert.Equal(run.Id, Assert.Single(runs.Items).Id);
    }

    [Fact]
    public async Task ListGenerationRuns_PlatformStaff_ReturnsOk()
    {
        await GenerateForPropertyOkAsync();
        var platformStaffClient = await Factory.CreatePlatformStaffClientAsync();

        var runs = await ListGenerationRunsOkAsync(client: platformStaffClient);

        Assert.Single(runs.Items);
    }

    [Fact]
    public async Task ListGenerationRuns_WithoutAuthentication_ReturnsUnauthorized()
    {
        var response = await Factory.CreateClient().GetAsync("/api/invoice-generation-runs");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ListGenerationRuns_BillingMonthNotFirstDay_ReturnsBadRequest()
    {
        var response = await Client.GetAsync($"/api/invoice-generation-runs?billingMonth={CurrentMonth.AddDays(1):yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadErrorsAsync(response)).TryGetProperty("billingMonth", out _));
    }
}
