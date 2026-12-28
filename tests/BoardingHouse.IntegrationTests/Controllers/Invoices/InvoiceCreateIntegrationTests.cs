using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.DTOs.UtilityReadings;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers.Invoices;

public class InvoiceCreateIntegrationTests(PostgresApiFactory factory) : InvoiceIntegrationTestBase(factory)
{
    private Task<HttpResponseMessage> PreviewAsync(CreateInvoiceRequest request, HttpClient? client = null) =>
        (client ?? Client).PostAsJsonAsync("/api/invoices/preview", request, JsonOptions);

    private async Task<InvoicePreviewResponse> PreviewOkAsync(CreateInvoiceRequest request)
    {
        var response = await PreviewAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<InvoicePreviewResponse>(response);
    }

    private async Task<(int Invoices, int Sequences)> CountInvoiceRowsAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (
            await context.Invoices.IgnoreQueryFilters().CountAsync(),
            await context.InvoiceNumberSequences.CountAsync());
    }

    [Fact]
    public async Task Preview_FullMonth_ReturnsRentDepositAndReadingLines()
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var internet = await CreateUtilityServiceAsync("Internet", 100_000, UtilityBillingMethod.Fixed, "month");
        var lease = await CreateActiveLeaseAsync([electricity.Id, internet.Id], depositAmount: 3_000_000);
        await RecordAsync(electricity.Id, CurrentMonth, previousValue: 100, currentValue: 220);

        var preview = await PreviewOkAsync(Request(lease.Id));

        Assert.True(preview.CanCreate);
        Assert.Empty(preview.Errors);
        Assert.Equal(OrganizationId, preview.OrganizationId);
        Assert.Equal(PropertyId, preview.PropertyId);
        Assert.Equal(RoomId, preview.RoomId);
        Assert.Equal("101", preview.RoomNumber);
        Assert.Equal(lease.Id, preview.LeaseId);
        Assert.Equal(CurrentMonth, preview.BillingMonth);
        // Billing day = day of StartDate (1st), already reached: due today (no grace days)
        Assert.Equal(Today, preview.DueDate);
        Assert.Equal(
            [
                $"Rent {CurrentMonth:MM/yyyy}",
                "Deposit",
                "Electricity: 100 → 220 (120 kWh)",
                $"Internet {CurrentMonth:MM/yyyy}"
            ],
            preview.Items.Select(i => i.Description));
        Assert.Equal([3_000_000m, 3_000_000m, 420_000m, 100_000m], preview.Items.Select(i => i.Amount));
        Assert.Equal([0, 1, 2, 3], preview.Items.Select(i => i.SortOrder));
        Assert.Equal(6_520_000, preview.TotalAmount);
    }

    [Fact]
    public async Task Preview_CustomItemsAndDiscount_AreIncluded()
    {
        var lease = await CreateActiveLeaseAsync();

        var preview = await PreviewOkAsync(Request(lease.Id) with
        {
            CustomItems = [new CreateInvoiceCustomItemRequest { Description = " Repair ", Quantity = 1, UnitPrice = 200_000 }],
            DiscountAmount = 100_000,
            DiscountReason = " Loyal tenant "
        });

        var custom = preview.Items.Last();
        Assert.Equal("Repair", custom.Description);
        Assert.Equal(InvoiceItemSourceType.Custom, custom.SourceType);
        Assert.Null(custom.SourceId);
        Assert.Equal("Loyal tenant", preview.DiscountReason);
        Assert.Equal(3_100_000, preview.TotalAmount);
    }

    [Fact]
    public async Task Preview_MissingReading_ReturnsCannotCreate()
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var lease = await CreateActiveLeaseAsync([electricity.Id]);

        var response = await PreviewAsync(Request(lease.Id));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var data = document.RootElement.GetProperty("data");
        Assert.False(data.GetProperty("canCreate").GetBoolean());
        var error = data.GetProperty("errors")[0];
        Assert.Equal("missingReading", error.GetProperty("code").GetString());
        Assert.Equal(electricity.Id, error.GetProperty("serviceId").GetGuid());
    }

    [Fact]
    public async Task Preview_FirstReading_ReturnsAWarning()
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var lease = await CreateActiveLeaseAsync([electricity.Id]);
        await RecordAsync(electricity.Id, CurrentMonth, previousValue: null, currentValue: 220);

        var preview = await PreviewOkAsync(Request(lease.Id));

        Assert.True(preview.CanCreate);
        Assert.DoesNotContain(preview.Items, i => i.SourceType == InvoiceItemSourceType.Utility);
        Assert.Equal(InvoiceIssueCode.ReadingWithoutConsumption, Assert.Single(preview.Warnings).Code);
    }

    [Fact]
    public async Task Preview_DoesNotWriteAnything()
    {
        var lease = await CreateActiveLeaseAsync(depositAmount: 3_000_000);

        await PreviewOkAsync(Request(lease.Id));

        Assert.Equal((0, 0), await CountInvoiceRowsAsync());
    }

    [Fact]
    public async Task Preview_UnknownLease_ReturnsNotFound()
    {
        var response = await PreviewAsync(Request(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Preview_LeaseOfAnotherOrganization_ReturnsNotFound()
    {
        var lease = await CreateActiveLeaseAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        var response = await PreviewAsync(Request(lease.Id), otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Preview_BillingMonthNotFirstDay_ReturnsBadRequest()
    {
        var response = await PreviewAsync(Request(Guid.NewGuid(), CurrentMonth.AddDays(1)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadErrorsAsync(response)).TryGetProperty("billingMonth", out _));
    }

    [Fact]
    public async Task Preview_WithoutLeaseId_ReturnsBadRequest()
    {
        var response = await PreviewAsync(Request(Guid.Empty));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadErrorsAsync(response)).TryGetProperty("leaseId", out _));
    }

    [Fact]
    public async Task Preview_Unauthenticated_ReturnsUnauthorized()
    {
        var response = await PreviewAsync(Request(Guid.NewGuid()), Factory.CreateClient());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Preview_WithoutInvoiceCreatePermission_ReturnsForbidden()
    {
        var lease = await CreateActiveLeaseAsync();
        var staffClient = await Factory.CreatePlatformStaffClientAsync();

        var response = await PreviewAsync(Request(lease.Id), staffClient);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Create_SameBodyAsPreview_SavesExactlyThePreviewedLines()
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var internet = await CreateUtilityServiceAsync("Internet", 100_000, UtilityBillingMethod.Fixed, "month");
        var lease = await CreateActiveLeaseAsync([electricity.Id, internet.Id], depositAmount: 3_000_000);
        await RecordAsync(electricity.Id, PreviousMonth, previousValue: 1_000, currentValue: 1_100);
        await RecordAsync(electricity.Id, CurrentMonth, previousValue: null, currentValue: 1_220);
        var request = Request(lease.Id) with
        {
            CustomItems = [new CreateInvoiceCustomItemRequest { Description = "Faucet repair", UnitPrice = 50_000 }],
            DiscountAmount = 20_000,
            DiscountReason = "Regular tenant",
            Notes = "Pay by transfer"
        };

        var preview = await PreviewOkAsync(request);
        var invoice = await CreateOkAsync(request);

        Assert.True(preview.CanCreate);
        Assert.Equal(
            preview.Items.Select(i => (i.Description, i.Quantity, i.UnitPrice, i.Amount, i.SortOrder, i.SourceType, i.SourceId)),
            invoice.Items.Select(i => (i.Description, i.Quantity, i.UnitPrice, i.Amount, i.SortOrder, i.SourceType, i.SourceId)));
        Assert.Equal(preview.Subtotal, invoice.Subtotal);
        Assert.Equal(preview.VatAmount, invoice.VatAmount);
        Assert.Equal(preview.TotalAmount, invoice.TotalAmount);
        Assert.Equal(preview.DueDate, invoice.DueDate);
        Assert.Equal(20_000, invoice.DiscountAmount);
        Assert.Equal("Regular tenant", invoice.DiscountReason);
        Assert.Equal("Pay by transfer", invoice.Notes);
        Assert.Equal(InvoiceStatus.Pending, invoice.Status);
        Assert.Equal($"INV-{CurrentMonth:yyyyMM}-0001", invoice.InvoiceNumber);
    }

    [Fact]
    public async Task Create_ReturnsCreatedWithLocationAndAddsPendingStatusHistory()
    {
        var lease = await CreateActiveLeaseAsync();

        var response = await CreateAsync(Request(lease.Id));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var invoice = await ReadDataAsync<InvoiceDetailResponse>(response);
        Assert.EndsWith($"/api/invoices/{invoice.Id}", response.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);

        var history = Assert.Single(await GetStatusHistoriesAsync(invoice.Id));
        Assert.Null(history.OldStatus);
        Assert.Equal(InvoiceStatus.Pending, history.NewStatus);
        Assert.Equal(ActorId, history.ChangedBy);
    }

    [Fact]
    public async Task Create_MissingReading_ReturnsBadRequest()
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var lease = await CreateActiveLeaseAsync([electricity.Id]);

        var response = await CreateAsync(Request(lease.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadErrorsAsync(response)).TryGetProperty("missingReading", out _));
        Assert.Equal(0, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task Create_DraftLease_ReturnsBadRequest()
    {
        var lease = await CreateDraftLeaseAsync();

        var response = await CreateAsync(Request(lease.Id));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadErrorsAsync(response)).TryGetProperty("leaseNotBillable", out _));
    }

    [Fact]
    public async Task Create_SameMonthTwice_ReturnsConflict()
    {
        var lease = await CreateActiveLeaseAsync();
        await CreateOkAsync(Request(lease.Id));

        var response = await CreateAsync(Request(lease.Id));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(1, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task Create_TwoConcurrentRequests_CreatesOneInvoice()
    {
        var lease = await CreateActiveLeaseAsync();

        var responses = await Task.WhenAll(CreateAsync(Request(lease.Id)), CreateAsync(Request(lease.Id)));

        Assert.Equal(
            [HttpStatusCode.Created, HttpStatusCode.Conflict],
            responses.Select(r => r.StatusCode).Order());
        Assert.Equal(1, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task Create_TwoMonthsConcurrently_BillsTheDepositOnce()
    {
        var lease = await CreateActiveLeaseAsync(depositAmount: 3_000_000);

        var responses = await Task.WhenAll(
            CreateAsync(Request(lease.Id, PreviousMonth)),
            CreateAsync(Request(lease.Id, CurrentMonth)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var invoices = await Task.WhenAll(responses.Select(ReadDataAsync<InvoiceDetailResponse>));
        Assert.Single(invoices.SelectMany(i => i.Items), i => i.SourceType == InvoiceItemSourceType.Deposit);
    }

    [Fact]
    public async Task Create_UnknownLease_ReturnsNotFound()
    {
        var response = await CreateAsync(Request(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Create_LeaseOfAnotherOrganization_ReturnsNotFound()
    {
        var lease = await CreateActiveLeaseAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        var response = await CreateAsync(Request(lease.Id), otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, await CountInvoicesAsync(lease.Id));
    }

    [Fact]
    public async Task Create_WithoutInvoiceCreatePermission_ReturnsForbidden()
    {
        var lease = await CreateActiveLeaseAsync();
        var staffClient = await Factory.CreatePlatformStaffClientAsync();

        var response = await CreateAsync(Request(lease.Id), staffClient);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Create_TwoLeasesOfTheOrganizationInTheSameMonth_NumbersThemInOrder()
    {
        var first = await CreateActiveLeaseAsync();
        var second = await CreateActiveLeaseAsync(roomId: await Client.CreateRoomAsync(PropertyId, "102"));

        var firstInvoice = await CreateOkAsync(Request(first.Id));
        var secondInvoice = await CreateOkAsync(Request(second.Id));

        Assert.Equal($"INV-{CurrentMonth:yyyyMM}-0001", firstInvoice.InvoiceNumber);
        Assert.Equal($"INV-{CurrentMonth:yyyyMM}-0002", secondInvoice.InvoiceNumber);
    }

    [Fact]
    public async Task Create_AnotherMonth_StartsNumberingAgain()
    {
        var lease = await CreateActiveLeaseAsync();

        var current = await CreateOkAsync(Request(lease.Id, CurrentMonth));
        var previous = await CreateOkAsync(Request(lease.Id, PreviousMonth));

        Assert.Equal($"INV-{CurrentMonth:yyyyMM}-0001", current.InvoiceNumber);
        Assert.Equal($"INV-{PreviousMonth:yyyyMM}-0001", previous.InvoiceNumber);
    }

    [Fact]
    public async Task Create_AnotherOrganization_StartsNumberingAgain()
    {
        var otherOrganizationId = await Client.CreateOrganizationAsync("Other Invoice Org", ActorId);
        var otherPropertyId = await Client.CreatePropertyAsync(otherOrganizationId, "Other Invoice Property");
        var otherLease = await CreateActiveLeaseAsync(roomId: await Client.CreateRoomAsync(otherPropertyId, "201"));
        var lease = await CreateActiveLeaseAsync();

        var invoice = await CreateOkAsync(Request(lease.Id));
        var otherInvoice = await CreateOkAsync(Request(otherLease.Id));

        Assert.Equal($"INV-{CurrentMonth:yyyyMM}-0001", invoice.InvoiceNumber);
        Assert.Equal($"INV-{CurrentMonth:yyyyMM}-0001", otherInvoice.InvoiceNumber);
        Assert.Equal(otherOrganizationId, otherInvoice.OrganizationId);
    }

    [Fact]
    public async Task Create_FailedRequest_DoesNotUseANumber()
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var withoutReading = await CreateActiveLeaseAsync([electricity.Id]);
        var lease = await CreateActiveLeaseAsync(roomId: await Client.CreateRoomAsync(PropertyId, "102"));

        Assert.Equal(HttpStatusCode.BadRequest, (await CreateAsync(Request(withoutReading.Id))).StatusCode);
        var invoice = await CreateOkAsync(Request(lease.Id));

        Assert.Equal($"INV-{CurrentMonth:yyyyMM}-0001", invoice.InvoiceNumber);
    }

    [Fact]
    public async Task Create_ReadingAlreadyInvoiced_IsNotBilledAgainNextMonth()
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var lease = await CreateActiveLeaseAsync([electricity.Id]);
        await RecordAsync(electricity.Id, PreviousMonth, previousValue: 100, currentValue: 150);
        var previous = await CreateOkAsync(Request(lease.Id, PreviousMonth));
        await RecordAsync(electricity.Id, CurrentMonth, previousValue: 150, currentValue: 200);

        var current = await CreateOkAsync(Request(lease.Id, CurrentMonth));

        var previousLine = Assert.Single(ItemsOf(previous, InvoiceItemSourceType.Utility));
        var currentLine = Assert.Single(ItemsOf(current, InvoiceItemSourceType.Utility));
        Assert.Equal("Electricity: 100 → 150 (50 kWh)", previousLine.Description);
        Assert.Equal("Electricity: 150 → 200 (50 kWh)", currentLine.Description);
        Assert.NotEqual(previousLine.SourceId, currentLine.SourceId);
    }

    [Fact]
    public async Task Create_EarlierReadingNotYetInvoiced_IsBilledWithItsPeriod()
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var lease = await CreateActiveLeaseAsync([electricity.Id]);
        await RecordAsync(electricity.Id, PreviousMonth, previousValue: 100, currentValue: 150);
        await RecordAsync(electricity.Id, CurrentMonth, previousValue: 150, currentValue: 200);

        var invoice = await CreateOkAsync(Request(lease.Id));

        Assert.Equal(
            [$"Electricity: 100 → 150 (50 kWh) (period {PreviousMonth:MM/yyyy})", "Electricity: 150 → 200 (50 kWh)"],
            ItemsOf(invoice, InvoiceItemSourceType.Utility).Select(i => i.Description));
    }

    [Fact]
    public async Task Create_AfterTheInvoiceOfTheMonthWasCancelled_BillsItsReadingsAndDepositAgain()
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var lease = await CreateActiveLeaseAsync([electricity.Id], depositAmount: 3_000_000);
        await RecordAsync(electricity.Id, CurrentMonth, previousValue: 100, currentValue: 150);
        var cancelled = await CreateOkAsync(Request(lease.Id));
        await CancelOkAsync(cancelled.Id);

        var invoice = await CreateOkAsync(Request(lease.Id));

        Assert.NotEqual(cancelled.Id, invoice.Id);
        Assert.Equal($"INV-{CurrentMonth:yyyyMM}-0002", invoice.InvoiceNumber);
        Assert.Equal(
            ItemsOf(cancelled, InvoiceItemSourceType.Utility).Select(i => i.SourceId),
            ItemsOf(invoice, InvoiceItemSourceType.Utility).Select(i => i.SourceId));
        Assert.Single(ItemsOf(invoice, InvoiceItemSourceType.Deposit));
    }

    [Fact]
    public async Task Create_DepositIsOnlyOnTheFirstInvoice()
    {
        var lease = await CreateActiveLeaseAsync(depositAmount: 3_000_000);

        var first = await CreateOkAsync(Request(lease.Id, PreviousMonth));
        var second = await CreateOkAsync(Request(lease.Id, CurrentMonth));

        var deposit = Assert.Single(ItemsOf(first, InvoiceItemSourceType.Deposit));
        Assert.Equal(3_000_000, deposit.Amount);
        Assert.Equal(lease.Id, deposit.SourceId);
        Assert.Empty(ItemsOf(second, InvoiceItemSourceType.Deposit));
    }

    [Fact]
    public async Task Create_RenewalLease_DoesNotBillTheDeposit()
    {
        var previousLease = await CreateActiveLeaseAsync(depositAmount: 3_000_000, startDate: PreviousMonth.AddMonths(-1));
        await CreateOkAsync(Request(previousLease.Id, PreviousMonth));
        await TerminateAsync(previousLease.Id);
        var startDate = Today.AddDays(1);
        var renewal = await CreateActiveLeaseAsync(
            depositAmount: 3_000_000, startDate: startDate, previousLeaseId: previousLease.Id);

        var invoice = await CreateOkAsync(Request(renewal.Id, BillingMonth.Of(startDate).FirstDay));

        Assert.Single(ItemsOf(invoice, InvoiceItemSourceType.Rent));
        Assert.Empty(ItemsOf(invoice, InvoiceItemSourceType.Deposit));
    }

    [Fact]
    public async Task Create_MonthAfterTheStay_BillsOnlyTheMoveOutReading()
    {
        var lease = await CreateLeaseMovedOutLastMonthAsync();

        var invoice = await CreateOkAsync(Request(lease.Id, CurrentMonth));

        var line = Assert.Single(invoice.Items);
        Assert.Equal(InvoiceItemSourceType.Utility, line.SourceType);
        Assert.Equal(
            $"Electricity: 100 → 130 (30 kWh) (move-out {Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)})",
            line.Description);
    }

    [Fact]
    public async Task Create_EarlierMonthThanAnUninvoicedPeriodicReading_LeavesTheMoveOutReadingForLater()
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var lease = await CreateActiveLeaseAsync([electricity.Id], startDate: PreviousMonth.AddMonths(-1));
        await RecordAsync(electricity.Id, CurrentMonth, previousValue: 100, currentValue: 120);
        await TerminateAsync(lease.Id);
        var moveOut = await Client.PostAsJsonAsync($"/api/rooms/{RoomId}/utility-readings", new RecordRoomUtilityReadingsRequest
        {
            Type = UtilityReadingType.MoveOut,
            LeaseId = lease.Id,
            Items = [new RecordRoomUtilityReadingItemRequest { ServiceId = electricity.Id, CurrentValue = 130 }]
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, moveOut.StatusCode);

        var earlier = await CreateOkAsync(Request(lease.Id, PreviousMonth));
        var current = await CreateOkAsync(Request(lease.Id, CurrentMonth));

        Assert.Empty(ItemsOf(earlier, InvoiceItemSourceType.Utility));
        Assert.Equal(
            ["Electricity: 100 → 120 (20 kWh)", $"Electricity: 120 → 130 (10 kWh) (move-out {Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)})"],
            ItemsOf(current, InvoiceItemSourceType.Utility).Select(i => i.Description));
    }
}
