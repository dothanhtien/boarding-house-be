using System.Net;
using System.Net.Http.Json;
using BoardingHouse.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Api.Common;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Application.DTOs.Properties;
using BoardingHouse.Application.DTOs.UtilityReadings;
using BoardingHouse.Application.DTOs.UtilityServices;
using BoardingHouse.Application.Jobs;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers.Invoices;

public abstract class InvoiceIntegrationTestBase(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    protected PostgresApiFactory Factory { get; } = factory;
    protected HttpClient Client { get; } = factory.CreateClient();

    protected static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    protected static DateOnly CurrentMonth => BillingMonth.Of(Today).FirstDay;

    // Leases start on the 1st of the month before, so the CurrentMonth invoice is a full month
    protected static DateOnly PreviousMonth => CurrentMonth.AddMonths(-1);

    // As invoice lines show the CurrentMonth period of those leases
    protected static string CurrentPeriod => $"{CurrentMonth:dd'/'MM'/'yyyy} - {CurrentMonth.AddMonths(1).AddDays(-1):dd'/'MM'/'yyyy}";

    protected Guid ActorId { get; private set; }
    protected Guid OrganizationId { get; private set; }
    protected Guid PropertyId { get; private set; }
    protected Guid RoomId { get; private set; }

    public async Task InitializeAsync()
    {
        await Factory.ResetAsync();
        ActorId = await Factory.LoginAsPlatformAdminAsync(Client);
        OrganizationId = await Client.CreateOrganizationAsync("Invoice Org", ActorId);
        PropertyId = await Client.CreatePropertyAsync(OrganizationId, "Invoice Property");
        RoomId = await Client.CreateRoomAsync(PropertyId, "101");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    protected async Task<UtilityServiceResponse> CreateUtilityServiceAsync(
        string name, decimal defaultUnitPrice, UtilityBillingMethod billingMethod, string unit)
    {
        var response = await Client.PostAsJsonAsync("/api/utility-services", new CreateUtilityServiceRequest
        {
            PropertyId = PropertyId,
            Name = name,
            Type = UtilityType.Other,
            BillingMethod = billingMethod,
            Unit = unit,
            DefaultUnitPrice = defaultUnitPrice,
            IsActive = true
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<UtilityServiceResponse>>(JsonOptions))!.Data!;
    }

    // Created + activated, starting on the 1st of the month before (startDate)
    protected async Task<LeaseResponse> CreateActiveLeaseAsync(
        IEnumerable<Guid>? serviceIds = null,
        decimal depositAmount = 0,
        decimal monthlyRent = 3_000_000,
        DateOnly? startDate = null,
        Guid? roomId = null,
        Guid? previousLeaseId = null,
        int? billingDay = null)
    {
        var lease = await CreateDraftLeaseAsync(
            serviceIds, depositAmount, monthlyRent, startDate, roomId, previousLeaseId, billingDay);

        var activateResponse = await Client.PostAsync($"/api/leases/{lease.Id}/activate", null);
        Assert.Equal(HttpStatusCode.OK, activateResponse.StatusCode);
        return lease;
    }

    protected async Task<LeaseResponse> CreateDraftLeaseAsync(
        IEnumerable<Guid>? serviceIds = null,
        decimal depositAmount = 0,
        decimal monthlyRent = 3_000_000,
        DateOnly? startDate = null,
        Guid? roomId = null,
        Guid? previousLeaseId = null,
        int? billingDay = null)
    {
        var createResponse = await Client.PostAsJsonAsync("/api/leases", new CreateLeaseRequest
        {
            RoomId = roomId ?? RoomId,
            PreviousLeaseId = previousLeaseId,
            StartDate = startDate ?? PreviousMonth,
            BillingDay = billingDay,
            MonthlyRent = monthlyRent,
            DepositAmount = depositAmount,
            Tenants = [new CreateLeaseTenantRequest { UserId = (await Factory.RegisterUserAsync("Tenant")).UserId, IsRepresentative = true }],
            UtilityServices = (serviceIds ?? []).Select(id => new CreateLeaseUtilityServiceRequest { ServiceId = id }).ToList()
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        return (await createResponse.Content.ReadFromJsonAsync<ApiResponse<LeaseResponse>>(JsonOptions))!.Data!;
    }

    protected async Task<Guid> GetRepresentativeIdAsync(Guid leaseId)
    {
        using var scope = Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().LeaseTenants
            .Where(t => t.LeaseId == leaseId && t.IsRepresentative)
            .Select(t => t.UserId)
            .SingleAsync();
    }

    protected async Task<Guid> AddTenantAsync(
        Guid leaseId, string fullName, DateOnly? joinedDate = null, DateOnly? leftDate = null)
    {
        var (userId, _) = await Factory.RegisterUserAsync(fullName);
        using var scope = Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = new LeaseTenant(leaseId, userId, isRepresentative: false, joinedDate, ActorId);
        tenant.SetLeftDate(leftDate);
        context.LeaseTenants.Add(tenant);
        await context.SaveChangesAsync();
        return userId;
    }

    protected async Task<HttpClient> LoginAsUserAsync(Guid userId)
    {
        using var scope = Factory.Services.CreateScope();
        var email = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users
            .Where(u => u.Id == userId)
            .Select(u => u.Email!)
            .SingleAsync();
        var client = Factory.CreateClient();
        await client.LoginAsync(email);
        return client;
    }

    protected async Task UpdateUserAsync(Guid userId, object values)
    {
        using var scope = Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        TestEntities.Set(await context.Users.SingleAsync(u => u.Id == userId), values);
        await context.SaveChangesAsync();
    }

    protected async Task TerminateAsync(Guid leaseId)
    {
        var response = await Client.PostAsJsonAsync(
            $"/api/leases/{leaseId}/terminate", new TerminateLeaseRequest { Reason = "Moving out" }, JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // Read on the 1st of the month before readingMonth (allowed by the ReadOn rule), billed to that month's lease
    protected async Task RecordAsync(Guid serviceId, DateOnly readingMonth, decimal? previousValue, decimal currentValue)
    {
        var response = await Client.PostAsJsonAsync($"/api/rooms/{RoomId}/utility-readings", new RecordRoomUtilityReadingsRequest
        {
            Type = UtilityReadingType.Periodic,
            ReadingMonth = readingMonth,
            ReadOn = readingMonth.AddMonths(-1),
            Items = [new RecordRoomUtilityReadingItemRequest { ServiceId = serviceId, CurrentValue = currentValue, PreviousValue = previousValue }]
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // Terminated with the tenants gone since the last day of last month; the move-out reading is taken today
    protected async Task<LeaseResponse> CreateLeaseMovedOutLastMonthAsync(int? billingDay = null)
    {
        var electricity = await CreateUtilityServiceAsync("Electricity", 3_500, UtilityBillingMethod.Metered, "kWh");
        var lease = await CreateActiveLeaseAsync([electricity.Id], billingDay: billingDay);
        var terminate = await Client.PostAsJsonAsync(
            $"/api/leases/{lease.Id}/terminate",
            new TerminateLeaseRequest { Reason = "Moving out", LeftDate = CurrentMonth.AddDays(-1) },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, terminate.StatusCode);

        var moveOut = await Client.PostAsJsonAsync($"/api/rooms/{RoomId}/utility-readings", new RecordRoomUtilityReadingsRequest
        {
            Type = UtilityReadingType.MoveOut,
            LeaseId = lease.Id,
            Items = [new RecordRoomUtilityReadingItemRequest { ServiceId = electricity.Id, PreviousValue = 100, CurrentValue = 130 }]
        }, JsonOptions);
        Assert.Equal(HttpStatusCode.Created, moveOut.StatusCode);
        return lease;
    }

    protected static CreateInvoiceRequest Request(Guid leaseId, DateOnly? billingMonth = null) => new()
    {
        LeaseId = leaseId,
        BillingMonth = billingMonth ?? CurrentMonth
    };

    protected Task<HttpResponseMessage> CreateAsync(CreateInvoiceRequest request, HttpClient? client = null) =>
        (client ?? Client).PostAsJsonAsync("/api/invoices", request, JsonOptions);

    protected async Task<InvoiceDetailResponse> CreateOkAsync(CreateInvoiceRequest request)
    {
        var response = await CreateAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadDataAsync<InvoiceDetailResponse>(response);
    }

    protected Task<HttpResponseMessage> GetAsync(Guid id, HttpClient? client = null) =>
        (client ?? Client).GetAsync($"/api/invoices/{id}");

    protected async Task<int> CountInvoicesAsync(Guid leaseId)
    {
        using var scope = Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Invoices.CountAsync(i => i.LeaseId == leaseId);
    }

    protected async Task SetInvoiceStateAsync(Guid id, InvoiceStatus status, decimal paidAmount = 0)
    {
        using var scope = Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var invoice = await context.Invoices.SingleAsync(i => i.Id == id);
        TestEntities.Set(invoice, new { Status = status, PaidAmount = paidAmount });
        await context.SaveChangesAsync();
    }

    protected async Task<List<InvoiceStatusHistory>> GetStatusHistoriesAsync(Guid invoiceId)
    {
        using var scope = Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().InvoiceStatusHistories
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(h => h.InvoiceId == invoiceId)
            .ToListAsync();
    }

    protected static List<InvoiceItemResponse> ItemsOf(InvoiceDetailResponse invoice, InvoiceItemSourceType sourceType) =>
        invoice.Items.Where(i => i.SourceType == sourceType).ToList();

    protected async Task SoftDeleteInvoiceAsync(Guid id)
    {
        using var scope = Factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var invoice = await context.Invoices.SingleAsync(i => i.Id == id);
        TestEntities.Set(invoice, new { DeletedAt = (DateTimeOffset?)DateTimeOffset.UtcNow, DeletedBy = (Guid?)SentinelActors.System });
        await context.SaveChangesAsync();
    }

    protected Task<HttpResponseMessage> PatchAsync(Guid id, UpdateInvoiceRequest request, HttpClient? client = null) =>
        (client ?? Client).PatchAsJsonAsync($"/api/invoices/{id}", request, JsonOptions);

    protected async Task<InvoiceDetailResponse> GetOkAsync(Guid id)
    {
        var response = await GetAsync(id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<InvoiceDetailResponse>(response);
    }

    // Rent 3,000,000 (sortOrder 0) + "Faucet repair" 50,000 (sortOrder 1), no VAT, no discount
    protected async Task<InvoiceDetailResponse> CreateEditableInvoiceAsync()
    {
        var lease = await CreateActiveLeaseAsync();
        return await CreateOkAsync(Request(lease.Id) with
        {
            CustomItems = [new CreateInvoiceCustomItemRequest { Description = "Faucet repair", UnitPrice = 50_000 }]
        });
    }

    protected Task<HttpResponseMessage> CancelAsync(Guid id, string reason = "Wrong meter reading", HttpClient? client = null) =>
        (client ?? Client).PostAsJsonAsync($"/api/invoices/{id}/cancel", new CancelInvoiceRequest { Reason = reason }, JsonOptions);

    protected async Task<InvoiceDetailResponse> CancelOkAsync(Guid id, string reason = "Wrong meter reading")
    {
        var response = await CancelAsync(id, reason);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<InvoiceDetailResponse>(response);
    }

    protected async Task<InvoiceStatusHistory> GetLastStatusHistoryAsync(Guid invoiceId) =>
        (await GetStatusHistoriesAsync(invoiceId)).OrderBy(h => h.ChangedAt).ThenBy(h => h.Id).Last();

    protected async Task SetDueDateAsync(Guid id, DateOnly dueDate)
    {
        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Invoices
            .Where(i => i.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.DueDate, dueDate));
    }

    protected async Task RunMarkOverdueInvoicesJobAsync()
    {
        using var scope = Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<MarkOverdueInvoicesJob>().RunAsync();
    }

    protected async Task SetOrganizationLateFeeAsync(LateFeeType type, decimal value)
    {
        var response = await Client.PatchAsJsonAsync(
            $"/api/organizations/{OrganizationId}/settings",
            new UpdateOrganizationSettingsRequest { LateFeeType = type, LateFeeValue = value },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    protected async Task SetPropertyLateFeeAsync(LateFeeType type, decimal value)
    {
        var response = await Client.PatchAsJsonAsync(
            $"/api/properties/{PropertyId}",
            new UpdatePropertyRequest { LateFeeType = type, LateFeeValue = value },
            JsonOptions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    protected async Task<List<Invoice>> GetInvoicesOfLeaseAsync(Guid leaseId)
    {
        using var scope = Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Invoices
            .AsNoTracking()
            .Where(i => i.LeaseId == leaseId)
            .ToListAsync();
    }

    protected async Task<List<InvoiceGenerationRun>> GetGenerationRunsAsync()
    {
        using var scope = Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().InvoiceGenerationRuns
            .AsNoTracking()
            .OrderBy(r => r.StartedAt)
            .ToListAsync();
    }
}
