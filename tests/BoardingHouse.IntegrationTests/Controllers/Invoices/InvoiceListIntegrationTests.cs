using System.Net;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.DTOs.Leases;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers.Invoices;

public class InvoiceListIntegrationTests(PostgresApiFactory factory) : InvoiceIntegrationTestBase(factory)
{
    private Task<HttpResponseMessage> ListAsync(string queryString = "", HttpClient? client = null) =>
        (client ?? Client).GetAsync($"/api/invoices{queryString}");

    private async Task<PagedResult<InvoiceResponse>> ListOkAsync(string queryString = "", HttpClient? client = null)
    {
        var response = await ListAsync(queryString, client);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<PagedResult<InvoiceResponse>>(response);
    }

    private sealed record ListData(
        Guid OtherOrganizationId,
        Guid OtherPropertyId,
        LeaseResponse Lease101,
        LeaseResponse Lease102,
        LeaseResponse Lease201,
        InvoiceDetailResponse Current101,   // INV-<current>-0001, 3_000_000
        InvoiceDetailResponse Current102,   // INV-<current>-0002, 2_000_000
        InvoiceDetailResponse Current201,   // INV-<current>-0003, 4_000_000 (second property)
        InvoiceDetailResponse Previous101,  // INV-<previous>-0001, 3_000_000
        InvoiceDetailResponse OtherOrg);    // INV-<current>-0001 of another organization, 1_000_000

    private async Task<ListData> CreateListDataAsync()
    {
        var secondPropertyId = await Client.CreatePropertyAsync(OrganizationId, "Second Property");
        var lease101 = await CreateActiveLeaseAsync(monthlyRent: 3_000_000);
        var lease102 = await CreateActiveLeaseAsync(monthlyRent: 2_000_000, roomId: await Client.CreateRoomAsync(PropertyId, "102"));
        var lease201 = await CreateActiveLeaseAsync(monthlyRent: 4_000_000, roomId: await Client.CreateRoomAsync(secondPropertyId, "201"));

        var otherOrganizationId = await Client.CreateOrganizationAsync("Other Invoice Org", ActorId);
        var otherPropertyId = await Client.CreatePropertyAsync(otherOrganizationId, "Other Invoice Property");
        var otherLease = await CreateActiveLeaseAsync(monthlyRent: 1_000_000, roomId: await Client.CreateRoomAsync(otherPropertyId, "301"));

        var current101 = await CreateOkAsync(Request(lease101.Id));
        var current102 = await CreateOkAsync(Request(lease102.Id));
        var current201 = await CreateOkAsync(Request(lease201.Id));
        var previous101 = await CreateOkAsync(Request(lease101.Id, PreviousMonth));
        var otherOrg = await CreateOkAsync(Request(otherLease.Id));

        return new ListData(otherOrganizationId, otherPropertyId, lease101, lease102, lease201,
            current101, current102, current201, previous101, otherOrg);
    }

    [Fact]
    public async Task GetById_ReturnsTheInvoiceWithItsLeaseRoomAndProperty()
    {
        var lease = await CreateActiveLeaseAsync(depositAmount: 3_000_000);
        var created = await CreateOkAsync(Request(lease.Id) with
        {
            CustomItems = [new CreateInvoiceCustomItemRequest { Description = "Faucet repair", UnitPrice = 50_000 }]
        });

        var response = await GetAsync(created.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var invoice = await ReadDataAsync<InvoiceDetailResponse>(response);
        Assert.Equal(created, invoice with { Items = created.Items });
        Assert.Equal(created.Items, invoice.Items);
        Assert.Equal([$"Rent {CurrentMonth:MM/yyyy}", "Deposit", "Faucet repair"], invoice.Items.Select(i => i.Description));
        Assert.Equal([0, 1, 2], invoice.Items.Select(i => i.SortOrder));
        Assert.Equal("Invoice Property", invoice.PropertyName);
        Assert.Equal(PropertyId, invoice.PropertyId);
        Assert.Equal(RoomId, invoice.RoomId);
        Assert.Equal("101", invoice.RoomNumber);
        Assert.Equal(lease.LeaseCode, invoice.LeaseCode);
        Assert.Equal(CurrentMonth, invoice.BillingMonth);
        Assert.Equal(6_050_000, invoice.TotalAmount);
        Assert.Equal(0, invoice.PaidAmount);
        Assert.Equal(6_050_000, invoice.RemainingAmount);
    }

    [Fact]
    public async Task GetById_UnknownInvoice_ReturnsNotFound()
    {
        var response = await GetAsync(Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetById_InvoiceOfAnotherOrganization_ReturnsNotFound()
    {
        var lease = await CreateActiveLeaseAsync();
        var invoice = await CreateOkAsync(Request(lease.Id));
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        var response = await GetAsync(invoice.Id, otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetById_PlatformStaff_ReturnsOk()
    {
        var lease = await CreateActiveLeaseAsync();
        var invoice = await CreateOkAsync(Request(lease.Id));
        var staffClient = await Factory.CreatePlatformStaffClientAsync();

        var response = await GetAsync(invoice.Id, staffClient);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_PlatformAdmin_ReturnsInvoicesOfEveryOrganizationByBillingMonthDesc()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync();

        Assert.Equal(5, page.TotalItems);
        Assert.Equal(1, page.Page);
        Assert.Equal(20, page.PageSize);
        Assert.Equal(1, page.TotalPages);
        Assert.Equal(
            new[] { data.Current101.Id, data.Current102.Id, data.Current201.Id, data.OtherOrg.Id }.Order(),
            page.Items.Take(4).Select(i => i.Id).Order());
        Assert.Equal(data.Previous101.Id, page.Items[4].Id);
    }

    [Fact]
    public async Task GetAll_ReturnsTheSummaryWithLeaseRoomAndProperty()
    {
        var lease = await CreateActiveLeaseAsync(depositAmount: 3_000_000);
        var created = await CreateOkAsync(Request(lease.Id) with { Notes = "First month" });

        var invoice = Assert.Single((await ListOkAsync()).Items);

        Assert.Equal(created.Id, invoice.Id);
        Assert.Equal(OrganizationId, invoice.OrganizationId);
        Assert.Equal(PropertyId, invoice.PropertyId);
        Assert.Equal("Invoice Property", invoice.PropertyName);
        Assert.Equal(RoomId, invoice.RoomId);
        Assert.Equal("101", invoice.RoomNumber);
        Assert.Equal(lease.Id, invoice.LeaseId);
        Assert.Equal(lease.LeaseCode, invoice.LeaseCode);
        Assert.Equal(created.InvoiceNumber, invoice.InvoiceNumber);
        Assert.Equal(CurrentMonth, invoice.BillingMonth);
        Assert.Equal(created.DueDate, invoice.DueDate);
        Assert.Equal(6_000_000, invoice.Subtotal);
        Assert.Equal(6_000_000, invoice.TotalAmount);
        Assert.Equal(0, invoice.PaidAmount);
        Assert.Equal(6_000_000, invoice.RemainingAmount);
        Assert.Equal(InvoiceStatus.Pending, invoice.Status);
        Assert.Equal("First month", invoice.Notes);
    }

    [Fact]
    public async Task GetAll_NoInvoices_ReturnsEmptyPage()
    {
        var page = await ListOkAsync();

        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalItems);
    }

    [Fact]
    public async Task GetAll_FilterByOrganizationId_ReturnsOnlyThatOrganization()
    {
        var data = await CreateListDataAsync();

        var own = await ListOkAsync($"?organizationId={OrganizationId}");
        var other = await ListOkAsync($"?organizationId={data.OtherOrganizationId}");

        Assert.Equal(4, own.TotalItems);
        Assert.All(own.Items, i => Assert.Equal(OrganizationId, i.OrganizationId));
        Assert.Equal([data.OtherOrg.Id], other.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetAll_OrganizationHeader_IsUsedWhenTheQueryHasNoOrganization()
    {
        var data = await CreateListDataAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/invoices");
        request.Headers.Add("X-Organization-Id", data.OtherOrganizationId.ToString());

        var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await ReadDataAsync<PagedResult<InvoiceResponse>>(response);
        Assert.Equal([data.OtherOrg.Id], page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetAll_OrganizationQuery_WinsOverTheHeader()
    {
        var data = await CreateListDataAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/invoices?organizationId={OrganizationId}");
        request.Headers.Add("X-Organization-Id", data.OtherOrganizationId.ToString());

        var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await ReadDataAsync<PagedResult<InvoiceResponse>>(response);
        Assert.Equal(4, page.TotalItems);
        Assert.All(page.Items, i => Assert.Equal(OrganizationId, i.OrganizationId));
    }

    [Fact]
    public async Task GetAll_FilterByPropertyId_ReturnsOnlyThatProperty()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync($"?propertyId={PropertyId}");

        Assert.Equal(
            new[] { data.Current101.Id, data.Current102.Id, data.Previous101.Id }.Order(),
            page.Items.Select(i => i.Id).Order());
        Assert.All(page.Items, i => Assert.Equal(PropertyId, i.PropertyId));
    }

    [Fact]
    public async Task GetAll_FilterByRoomId_ReturnsOnlyThatRoom()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync($"?roomId={RoomId}");

        Assert.Equal([data.Current101.Id, data.Previous101.Id], page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetAll_FilterByLeaseId_ReturnsOnlyThatLease()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync($"?leaseId={data.Lease102.Id}");

        Assert.Equal([data.Current102.Id], page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetAll_FilterByStatus_ReturnsOnlyThatStatus()
    {
        var data = await CreateListDataAsync();
        await SetInvoiceStateAsync(data.Current102.Id, InvoiceStatus.Paid, paidAmount: 2_000_000);

        var paid = await ListOkAsync("?status=paid");
        var pending = await ListOkAsync("?status=pending");

        var paidInvoice = Assert.Single(paid.Items);
        Assert.Equal(data.Current102.Id, paidInvoice.Id);
        Assert.Equal(InvoiceStatus.Paid, paidInvoice.Status);
        Assert.Equal(2_000_000, paidInvoice.PaidAmount);
        Assert.Equal(0, paidInvoice.RemainingAmount);
        Assert.Equal(4, pending.TotalItems);
        Assert.DoesNotContain(pending.Items, i => i.Id == data.Current102.Id);
    }

    [Fact]
    public async Task GetAll_FilterByBillingMonth_ReturnsOnlyThatMonth()
    {
        var data = await CreateListDataAsync();

        var previous = await ListOkAsync($"?billingMonth={PreviousMonth:yyyy-MM-dd}");
        var current = await ListOkAsync($"?billingMonth={CurrentMonth:yyyy-MM-dd}");
        var next = await ListOkAsync($"?billingMonth={CurrentMonth.AddMonths(1):yyyy-MM-dd}");

        Assert.Equal([data.Previous101.Id], previous.Items.Select(i => i.Id));
        Assert.Equal(4, current.TotalItems);
        Assert.All(current.Items, i => Assert.Equal(CurrentMonth, i.BillingMonth));
        Assert.Empty(next.Items);
    }

    [Fact]
    public async Task GetAll_CombinedFilters_AreAppliedTogether()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync($"?propertyId={PropertyId}&billingMonth={CurrentMonth:yyyy-MM-dd}&status=pending");

        Assert.Equal(
            new[] { data.Current101.Id, data.Current102.Id }.Order(),
            page.Items.Select(i => i.Id).Order());
    }

    [Fact]
    public async Task GetAll_SearchByInvoiceNumber_IsCaseInsensitive()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync($"?organizationId={OrganizationId}&search={data.Current102.InvoiceNumber.ToLowerInvariant()}");

        Assert.Equal([data.Current102.Id], page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetAll_SearchByInvoiceNumberPrefix_ReturnsEveryMatch()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync($"?search=INV-{PreviousMonth:yyyyMM}");

        Assert.Equal([data.Previous101.Id], page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetAll_SearchByLeaseCode_ReturnsTheInvoicesOfThatLease()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync($"?search={Uri.EscapeDataString($"  {data.Lease201.LeaseCode}  ")}");

        Assert.Equal([data.Current201.Id], page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetAll_SearchWithLikeWildcards_IsMatchedLiterally()
    {
        await CreateListDataAsync();

        var page = await ListOkAsync($"?search={Uri.EscapeDataString("INV%")}");

        Assert.Empty(page.Items);
    }

    [Fact]
    public async Task GetAll_SortByTotalAmountAsc_OrdersByTotal()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync($"?billingMonth={CurrentMonth:yyyy-MM-dd}&sortBy=totalAmount&sortOrder=asc");

        Assert.Equal(
            [data.OtherOrg.Id, data.Current102.Id, data.Current101.Id, data.Current201.Id],
            page.Items.Select(i => i.Id));
        Assert.Equal([1_000_000m, 2_000_000m, 3_000_000m, 4_000_000m], page.Items.Select(i => i.TotalAmount));
    }

    [Fact]
    public async Task GetAll_SortByTotalAmountDesc_OrdersByTotal()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync($"?billingMonth={CurrentMonth:yyyy-MM-dd}&sortBy=totalAmount&sortOrder=desc");

        Assert.Equal(
            [data.Current201.Id, data.Current101.Id, data.Current102.Id, data.OtherOrg.Id],
            page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetAll_SortByInvoiceNumberAsc_OrdersByNumber()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync($"?organizationId={OrganizationId}&sortBy=invoiceNumber&sortOrder=asc");

        Assert.Equal(
            [data.Previous101.Id, data.Current101.Id, data.Current102.Id, data.Current201.Id],
            page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetAll_SortByBillingMonthAsc_PutsTheEarlierMonthFirst()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync("?sortBy=billingMonth&sortOrder=asc");

        Assert.Equal(data.Previous101.Id, page.Items[0].Id);
    }

    [Fact]
    public async Task GetAll_UnknownSortBy_FallsBackToBillingMonth()
    {
        var data = await CreateListDataAsync();

        var page = await ListOkAsync("?sortBy=unknown&sortOrder=asc");

        Assert.Equal(5, page.TotalItems);
        Assert.Equal(data.Previous101.Id, page.Items[0].Id);
    }

    [Fact]
    public async Task GetAll_Paging_ReturnsTheRequestedPage()
    {
        var data = await CreateListDataAsync();

        var first = await ListOkAsync($"?organizationId={OrganizationId}&sortBy=invoiceNumber&sortOrder=asc&page=1&pageSize=3");
        var second = await ListOkAsync($"?organizationId={OrganizationId}&sortBy=invoiceNumber&sortOrder=asc&page=2&pageSize=3");

        Assert.Equal(4, first.TotalItems);
        Assert.Equal(2, first.TotalPages);
        Assert.Equal(3, first.Items.Count);
        Assert.Equal(2, second.Page);
        Assert.Equal(3, second.PageSize);
        Assert.Equal([data.Current201.Id], second.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetAll_SoftDeletedInvoice_IsNotListed()
    {
        var data = await CreateListDataAsync();
        await SoftDeleteInvoiceAsync(data.Current102.Id);

        var page = await ListOkAsync();

        Assert.Equal(4, page.TotalItems);
        Assert.DoesNotContain(page.Items, i => i.Id == data.Current102.Id);
    }

    [Fact]
    public async Task GetAll_InvoiceOfATerminatedLease_IsStillListed()
    {
        var lease = await CreateActiveLeaseAsync();
        var invoice = await CreateOkAsync(Request(lease.Id));
        await TerminateAsync(lease.Id);

        var page = await ListOkAsync($"?leaseId={lease.Id}");

        Assert.Equal([invoice.Id], page.Items.Select(i => i.Id));
    }

    [Fact]
    public async Task GetAll_OrganizationMember_SeesOnlyItsOrganization()
    {
        var data = await CreateListDataAsync();
        var memberClient = await Factory.CreateOrganizationMemberClientAsync(OrganizationId);

        var page = await ListOkAsync(client: memberClient);

        Assert.Equal(4, page.TotalItems);
        Assert.DoesNotContain(page.Items, i => i.Id == data.OtherOrg.Id);
        Assert.All(page.Items, i => Assert.Equal(OrganizationId, i.OrganizationId));
    }

    [Fact]
    public async Task GetAll_OrganizationMember_FilterByItsOrganization_ReturnsOk()
    {
        await CreateListDataAsync();
        var memberClient = await Factory.CreateOrganizationMemberClientAsync(OrganizationId, RoleSlugs.OrganizationAdmin);

        var page = await ListOkAsync($"?organizationId={OrganizationId}", memberClient);

        Assert.Equal(4, page.TotalItems);
    }

    [Fact]
    public async Task GetAll_MemberOfAnotherOrganization_SeesNoneOfThisOrganizationInvoices()
    {
        await CreateListDataAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        var page = await ListOkAsync(client: otherClient);

        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalItems);
    }

    [Fact]
    public async Task GetAll_OrganizationIdOfAnotherOrganization_ReturnsNotFound()
    {
        await CreateListDataAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();

        var response = await ListAsync($"?organizationId={OrganizationId}", otherClient);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_OrganizationHeaderOfAnotherOrganization_ReturnsNotFound()
    {
        await CreateListDataAsync();
        var (otherClient, _) = await Factory.CreateOtherOrganizationMemberClientAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/invoices");
        request.Headers.Add("X-Organization-Id", OrganizationId.ToString());

        var response = await otherClient.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_OrganizationMember_FilterByPropertyOfAnotherOrganization_ReturnsEmpty()
    {
        var data = await CreateListDataAsync();
        var memberClient = await Factory.CreateOrganizationMemberClientAsync(OrganizationId);

        var page = await ListOkAsync($"?propertyId={data.OtherPropertyId}", memberClient);

        Assert.Empty(page.Items);
    }

    [Fact]
    public async Task GetAll_PlatformStaff_ReturnsOk()
    {
        await CreateListDataAsync();
        var staffClient = await Factory.CreatePlatformStaffClientAsync();

        var page = await ListOkAsync(client: staffClient);

        Assert.Equal(5, page.TotalItems);
    }

    [Fact]
    public async Task GetAll_WithoutInvoiceReadPermission_ReturnsForbidden()
    {
        var (client, _) = await Factory.RegisterAndLoginAsync("No Role");

        var response = await ListAsync(client: client);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_Unauthenticated_ReturnsUnauthorized()
    {
        var response = await ListAsync(client: Factory.CreateClient());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetAll_BillingMonthNotFirstDay_ReturnsBadRequest()
    {
        var response = await ListAsync($"?billingMonth={CurrentMonth.AddDays(1):yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = await ReadErrorsAsync(response);
        Assert.True(errors.TryGetProperty("BillingMonth", out _) || errors.TryGetProperty("billingMonth", out _));
    }
}
