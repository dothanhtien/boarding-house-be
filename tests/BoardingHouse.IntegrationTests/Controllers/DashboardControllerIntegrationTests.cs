using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Api.Common;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.Dashboard;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Seed;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Controllers;

public class DashboardControllerIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private const string Password = "password123";

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private static BillingMonth CurrentMonth => BillingMonth.Of(Today);
    private static BillingMonth PreviousMonth => CurrentMonth.AddMonths(-1);

    private Guid _organizationId;
    private Guid _otherOrganizationId;
    private Guid _propertyBId;
    private Guid _otherPropertyId;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();

        var (adminId, adminEmail) = await RegisterUserAsync("Dashboard Admin");
        await factory.GrantPlatformAdminRoleAsync(adminId);
        await LoginAsync(_client, adminEmail);

        await SeedAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task SeedAsync()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // lease_status_histories.changed_by references users, so the actor must be a real user
        var staff = TestEntities.New<User>(new { FullName = "Staff", PasswordHash = "hash", CreatedBy = SentinelActors.System });
        var tenant = TestEntities.New<User>(new { FullName = "Tenant One", PasswordHash = "hash", IsActive = true, CreatedBy = SentinelActors.System });
        var organization = TestEntities.New<Organization>(new { Name = "Dashboard Org", CreatedBy = staff.Id });
        var otherOrganization = TestEntities.New<Organization>(new { Name = "Other Org", CreatedBy = staff.Id });
        var propertyA = TestEntities.New<Property>(new { OrganizationId = organization.Id, Name = "Property A", CreatedBy = staff.Id });
        var propertyB = TestEntities.New<Property>(new { OrganizationId = organization.Id, Name = "Property B", CreatedBy = staff.Id });
        var otherProperty = TestEntities.New<Property>(new { OrganizationId = otherOrganization.Id, Name = "Other Property", CreatedBy = staff.Id });
        context.AddRange(staff, tenant, organization, otherOrganization, propertyA, propertyB, otherProperty);

        var invoiceCount = 0;

        Room AddRoom(Property property, string roomNumber, RoomStatus status)
        {
            var room = TestEntities.Set(TestRooms.New(property.Id, roomNumber, createdBy: staff.Id), new { RoomStatus = status });
            context.Add(room);
            return room;
        }

        Lease AddLease(Room room, Guid organizationId, string leaseCode, LeaseStatus status, DateOnly? endDate)
        {
            var lease = Lease.CreateDraft(
                organizationId, room, previousLeaseId: null, leaseCode, PreviousMonth.FirstDay, endDate, billingDay: null,
                monthlyRent: 3_000_000, depositAmount: 0,
                [new TenantChange { UserId = tenant.Id, IsRepresentative = true }],
                new Dictionary<Guid, User> { [tenant.Id] = tenant }, [], DateTimeOffset.UtcNow, staff.Id);
            TestEntities.Set(lease, new { Status = status });
            context.Add(lease);
            return lease;
        }

        Invoice AddInvoice(Lease lease, BillingMonth month, decimal total, decimal paid, InvoiceStatus status)
        {
            var invoice = TestEntities.New<Invoice>(new
            {
                lease.OrganizationId,
                LeaseId = lease.Id,
                InvoiceNumber = $"INV-{++invoiceCount:D4}",
                BillingMonth = month,
                DueDate = month.FirstDay.AddDays(9),
                Subtotal = total,
                TotalAmount = total,
                PaidAmount = paid,
                Status = status,
                CreatedBy = staff.Id
            });
            context.Add(invoice);
            return invoice;
        }

        void AddPayment(Invoice invoice, decimal amount, PaymentMethod method, PaymentStatus status, BillingMonth month)
        {
            // An hour into the month, so a run across UTC midnight on the 1st still lands in the intended month
            var paidAt = new DateTimeOffset(month.FirstDay.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddHours(1);
            context.Add(TestEntities.New<Payment>(new
            {
                InvoiceId = invoice.Id,
                Amount = amount,
                Method = method,
                Status = status,
                PaymentDate = paidAt,
                ConfirmedAt = status == PaymentStatus.Confirmed ? paidAt : (DateTimeOffset?)null,
                VoidedAt = status == PaymentStatus.Voided ? paidAt : (DateTimeOffset?)null,
                VoidReason = status == PaymentStatus.Voided ? "Bounced transfer" : null,
                CreatedBy = staff.Id
            }));
        }

        var lease1 = AddLease(AddRoom(propertyA, "101", RoomStatus.Occupied), organization.Id, "HD-001", LeaseStatus.Active, Today.AddDays(10));
        var lease2 = AddLease(AddRoom(propertyA, "102", RoomStatus.Occupied), organization.Id, "HD-002", LeaseStatus.Active, endDate: null);
        AddLease(AddRoom(propertyA, "103", RoomStatus.Available), organization.Id, "HD-003", LeaseStatus.Draft, Today.AddDays(20));
        AddRoom(propertyA, "104", RoomStatus.Maintenance);
        var lease4 = AddLease(AddRoom(propertyB, "201", RoomStatus.Occupied), organization.Id, "HD-004", LeaseStatus.Active, Today.AddDays(60));
        AddRoom(propertyB, "202", RoomStatus.Reserved);

        var paid = AddInvoice(lease1, CurrentMonth, 3_000_000, 3_000_000, InvoiceStatus.Paid);
        AddInvoice(lease1, CurrentMonth, 9_000_000, 0, InvoiceStatus.Cancelled);
        var partial = AddInvoice(lease2, CurrentMonth, 2_000_000, 500_000, InvoiceStatus.Partial);
        AddInvoice(lease2, PreviousMonth, 1_500_000, 0, InvoiceStatus.Overdue);
        var pending = AddInvoice(lease4, CurrentMonth, 4_000_000, 0, InvoiceStatus.Pending);
        var paidLastMonth = AddInvoice(lease4, PreviousMonth, 1_000_000, 1_000_000, InvoiceStatus.Paid);

        AddPayment(paid, 3_000_000, PaymentMethod.Cash, PaymentStatus.Confirmed, CurrentMonth);
        AddPayment(partial, 500_000, PaymentMethod.BankTransfer, PaymentStatus.Confirmed, CurrentMonth);
        AddPayment(partial, 200_000, PaymentMethod.Cash, PaymentStatus.Pending, CurrentMonth);
        AddPayment(pending, 4_000_000, PaymentMethod.VnPay, PaymentStatus.Pending, CurrentMonth);
        AddPayment(pending, 100_000, PaymentMethod.Cash, PaymentStatus.Voided, CurrentMonth);
        AddPayment(paidLastMonth, 1_000_000, PaymentMethod.Cash, PaymentStatus.Confirmed, PreviousMonth);

        var otherLease = AddLease(
            AddRoom(otherProperty, "301", RoomStatus.Occupied), otherOrganization.Id, "HD-OTHER", LeaseStatus.Active, Today.AddDays(5));
        var otherInvoice = AddInvoice(otherLease, CurrentMonth, 7_000_000, 7_000_000, InvoiceStatus.Paid);
        AddPayment(otherInvoice, 7_000_000, PaymentMethod.Cash, PaymentStatus.Confirmed, CurrentMonth);

        await context.SaveChangesAsync();

        _organizationId = organization.Id;
        _otherOrganizationId = otherOrganization.Id;
        _propertyBId = propertyB.Id;
        _otherPropertyId = otherProperty.Id;
    }

    private static string ExtractAccessTokenCookie(HttpResponseMessage response)
    {
        var setCookieHeader = response.Headers.GetValues("Set-Cookie")
            .Single(h => h.StartsWith("accessToken=", StringComparison.Ordinal));

        return setCookieHeader.Split(';')[0]["accessToken=".Length..];
    }

    private static async Task LoginAsync(HttpClient client, string email)
    {
        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Identifier = email, Password = Password });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ExtractAccessTokenCookie(loginResponse));
    }

    private async Task<(Guid UserId, string Email)> RegisterUserAsync(string fullName)
    {
        var email = $"user-{Guid.NewGuid():N}@test.com";
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = email,
            Phone = $"09{Random.Shared.Next(10000000, 99999999)}",
            Password = Password,
            PasswordConfirmation = Password,
            FullName = fullName
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = (await response.Content.ReadFromJsonAsync<ApiResponse<UserResponse>>())!.Data!;
        return (user.Id, email);
    }

    private async Task<HttpClient> CreateOrganizationMemberClientAsync(Guid organizationId, string roleSlug)
    {
        var (memberId, email) = await RegisterUserAsync("Organization Member");

        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await RbacSeeder.SeedAsync(context);

            var role = await context.Roles.SingleAsync(r => r.Slug == roleSlug);
            context.OrganizationMembers.Add(OrganizationMember.Create(organizationId, memberId, role, SentinelActors.System));
            await context.SaveChangesAsync();
        }

        var client = factory.CreateClient();
        await LoginAsync(client, email);
        return client;
    }

    private static async Task<T> ReadDataAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<T>>(JsonOptions))!.Data!;

    private Task<HttpResponseMessage> GetSummaryAsync(string queryString, HttpClient? client = null) =>
        (client ?? _client).GetAsync($"/api/dashboard/summary?{queryString}");

    private async Task<DashboardSummaryResponse> GetSummaryOkAsync(string queryString, HttpClient? client = null)
    {
        var response = await GetSummaryAsync(queryString, client);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<DashboardSummaryResponse>(response);
    }

    [Fact]
    public async Task Summary_AggregatesTheWholeOrganization()
    {
        var summary = await GetSummaryOkAsync($"organizationId={_organizationId}");

        Assert.Equal(CurrentMonth.FirstDay, summary.Month);
        Assert.Equal(new DashboardRoomsResponse
        {
            Total = 6, Available = 1, Reserved = 1, Occupied = 3, Maintenance = 1, OccupancyRate = 0.6m
        }, summary.Rooms);

        Assert.Equal(3, summary.Leases.Active);
        Assert.Equal(1, summary.Leases.Draft);
        Assert.Equal(1, summary.Leases.ExpiringSoon);
        var expiring = Assert.Single(summary.Leases.ExpiringLeases);
        Assert.Equal("HD-001", expiring.LeaseCode);
        Assert.Equal("Property A", expiring.PropertyName);
        Assert.Equal("101", expiring.RoomNumber);
        Assert.Equal(Today.AddDays(10), expiring.EndDate);
        Assert.Equal("Tenant One", expiring.RepresentativeName);

        Assert.Equal(new DashboardBillingResponse
        {
            InvoiceCount = 3, PaidInvoiceCount = 1, InvoicedAmount = 9_000_000, PaidAmount = 3_500_000, OutstandingAmount = 5_500_000
        }, summary.Billing);
        Assert.Equal(new DashboardCollectionsResponse
        {
            ConfirmedCount = 2, CollectedAmount = 3_500_000, AwaitingConfirmationCount = 1, AwaitingConfirmationAmount = 200_000
        }, summary.Collections);
        Assert.Equal(new DashboardReceivablesResponse
        {
            UnpaidInvoiceCount = 3, OutstandingAmount = 7_000_000, OverdueInvoiceCount = 1, OverdueAmount = 1_500_000
        }, summary.Receivables);
    }

    [Fact]
    public async Task Summary_FiltersByProperty()
    {
        var summary = await GetSummaryOkAsync($"organizationId={_organizationId}&propertyId={_propertyBId}");

        Assert.Equal(new DashboardRoomsResponse
        {
            Total = 2, Available = 0, Reserved = 1, Occupied = 1, Maintenance = 0, OccupancyRate = 0.5m
        }, summary.Rooms);
        Assert.Equal(1, summary.Leases.Active);
        Assert.Equal(0, summary.Leases.Draft);
        Assert.Equal(0, summary.Leases.ExpiringSoon);
        Assert.Empty(summary.Leases.ExpiringLeases);
        Assert.Equal(new DashboardBillingResponse
        {
            InvoiceCount = 1, PaidInvoiceCount = 0, InvoicedAmount = 4_000_000, PaidAmount = 0, OutstandingAmount = 4_000_000
        }, summary.Billing);
        Assert.Equal(new DashboardCollectionsResponse
        {
            ConfirmedCount = 0, CollectedAmount = 0, AwaitingConfirmationCount = 0, AwaitingConfirmationAmount = 0
        }, summary.Collections);
        Assert.Equal(new DashboardReceivablesResponse
        {
            UnpaidInvoiceCount = 1, OutstandingAmount = 4_000_000, OverdueInvoiceCount = 0, OverdueAmount = 0
        }, summary.Receivables);
    }

    [Fact]
    public async Task Summary_PastMonth_MovesBillingAndCollectionsButNotReceivables()
    {
        var summary = await GetSummaryOkAsync($"organizationId={_organizationId}&month={PreviousMonth.FirstDay:yyyy-MM-dd}");

        Assert.Equal(PreviousMonth.FirstDay, summary.Month);
        Assert.Equal(new DashboardBillingResponse
        {
            InvoiceCount = 2, PaidInvoiceCount = 1, InvoicedAmount = 2_500_000, PaidAmount = 1_000_000, OutstandingAmount = 1_500_000
        }, summary.Billing);
        Assert.Equal(1, summary.Collections.ConfirmedCount);
        Assert.Equal(1_000_000, summary.Collections.CollectedAmount);
        Assert.Equal(7_000_000, summary.Receivables.OutstandingAmount);
    }

    [Fact]
    public async Task Summary_ExpiringWithinDays_WidensTheWindow()
    {
        var summary = await GetSummaryOkAsync($"organizationId={_organizationId}&expiringWithinDays=90");

        Assert.Equal(2, summary.Leases.ExpiringSoon);
        Assert.Equal(new[] { "HD-001", "HD-004" }, summary.Leases.ExpiringLeases.Select(l => l.LeaseCode));
    }

    [Fact]
    public async Task Summary_OrganizationFromHeader_Returns200()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/dashboard/summary");
        request.Headers.Add("X-Organization-Id", _organizationId.ToString());

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(6, (await ReadDataAsync<DashboardSummaryResponse>(response)).Rooms.Total);
    }

    [Fact]
    public async Task Summary_WithoutOrganization_Returns400()
    {
        var response = await GetSummaryAsync("");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("month=2026-11-15")]
    [InlineData("month=9999-12-01")]
    [InlineData("expiringWithinDays=0")]
    [InlineData("expiringWithinDays=91")]
    public async Task Summary_InvalidQuery_Returns400(string queryString)
    {
        var response = await GetSummaryAsync($"organizationId={_organizationId}&{queryString}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Summary_PropertyOfAnotherOrganization_Returns404()
    {
        var response = await GetSummaryAsync($"organizationId={_organizationId}&propertyId={_otherPropertyId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Summary_OrganizationStaff_SeesOnlyTheirOrganization()
    {
        var staff = await CreateOrganizationMemberClientAsync(_otherOrganizationId, RoleSlugs.OrganizationStaff);

        var own = await GetSummaryOkAsync($"organizationId={_otherOrganizationId}", staff);
        var other = await GetSummaryAsync($"organizationId={_organizationId}", staff);

        Assert.Equal(7_000_000, own.Collections.CollectedAmount);
        Assert.Equal("HD-OTHER", Assert.Single(own.Leases.ExpiringLeases).LeaseCode);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }

    [Fact]
    public async Task Summary_UserWithoutPermission_Returns403()
    {
        var (_, email) = await RegisterUserAsync("Plain User");
        var client = factory.CreateClient();
        await LoginAsync(client, email);

        var response = await GetSummaryAsync($"organizationId={_organizationId}", client);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Revenue_ReturnsEveryMonthOfTheRange()
    {
        var from = CurrentMonth.AddMonths(-2).FirstDay;
        var response = await _client.GetAsync(
            $"/api/dashboard/revenue?organizationId={_organizationId}&from={from:yyyy-MM-dd}&to={CurrentMonth.FirstDay:yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var revenue = await ReadDataAsync<List<DashboardMonthlyRevenueResponse>>(response);
        Assert.Equal(
        new[]
        {
            new DashboardMonthlyRevenueResponse { Month = from, InvoicedAmount = 0, CollectedAmount = 0, OutstandingAmount = 0 },
            new DashboardMonthlyRevenueResponse
            {
                Month = PreviousMonth.FirstDay, InvoicedAmount = 2_500_000, CollectedAmount = 1_000_000, OutstandingAmount = 1_500_000
            },
            new DashboardMonthlyRevenueResponse
            {
                Month = CurrentMonth.FirstDay, InvoicedAmount = 9_000_000, CollectedAmount = 3_500_000, OutstandingAmount = 5_500_000
            }
        }, revenue);
    }

    [Fact]
    public async Task Revenue_DefaultsToSixMonthsEndingThisMonth()
    {
        var response = await _client.GetAsync($"/api/dashboard/revenue?organizationId={_organizationId}&propertyId={_propertyBId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var revenue = await ReadDataAsync<List<DashboardMonthlyRevenueResponse>>(response);
        Assert.Equal(6, revenue.Count);
        Assert.Equal(CurrentMonth.AddMonths(-5).FirstDay, revenue[0].Month);
        Assert.Equal(CurrentMonth.FirstDay, revenue[^1].Month);
        Assert.Equal(4_000_000, revenue[^1].InvoicedAmount);
        Assert.Equal(0, revenue[^1].CollectedAmount);
        Assert.Equal(1_000_000, revenue[^2].CollectedAmount);
    }

    [Theory]
    [InlineData("from=2026-01-15")]
    [InlineData("from=2024-01-01&to=2026-01-01")]
    [InlineData("from=2026-03-01&to=2026-02-01")]
    [InlineData("to=9999-12-01")]
    [InlineData("from=9999-01-01&to=9999-12-01")]
    [InlineData("to=0001-01-01")]
    public async Task Revenue_InvalidRange_Returns400(string queryString)
    {
        var response = await _client.GetAsync($"/api/dashboard/revenue?organizationId={_organizationId}&{queryString}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Revenue_OrganizationOutOfScope_Returns404()
    {
        var staff = await CreateOrganizationMemberClientAsync(_otherOrganizationId, RoleSlugs.OrganizationStaff);

        var response = await staff.GetAsync($"/api/dashboard/revenue?organizationId={_organizationId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
