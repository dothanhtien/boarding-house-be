using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.DTOs.Payments;
using BoardingHouse.Application.DTOs.Tasks;
using BoardingHouse.Application.DTOs.UtilityReadings;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Domain.Properties;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Domain.Utilities;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.IntegrationTests.Fixtures;
using static BoardingHouse.IntegrationTests.Fixtures.TestJson;

namespace BoardingHouse.IntegrationTests.Controllers;

public class TasksControllerIntegrationTests(PostgresApiFactory factory)
    : IClassFixture<PostgresApiFactory>, IAsyncLifetime
{
    private readonly HttpClient _client = factory.CreateClient();

    private static readonly DateOnly SyncDay = new(2026, 12, 10);
    private static readonly BillingMonth November = BillingMonth.Of(new DateOnly(2026, 11, 1));
    private static readonly BillingMonth December = BillingMonth.Of(new DateOnly(2026, 12, 1));
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private Guid _staffId;
    private Guid _organizationId;
    private Guid _otherOrganizationId;
    private Guid _propertyId;
    private Guid _otherPropertyId;
    private Guid _electricityId;
    private Guid _tenantId;
    private Guid _leaseAId;
    private Guid _leaseBId;
    private Guid _leaseDId;
    private Guid _leaseFId;
    private Guid _room101Id;
    private Guid _invoiceAId;

    public async Task InitializeAsync()
    {
        await factory.ResetAsync();

        await factory.LoginAsPlatformAdminAsync(_client);

        await SeedAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task SeedAsync()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;

        var staff = TestEntities.New<User>(new { FullName = "Staff", PasswordHash = "hash", CreatedBy = SentinelActors.System });
        var tenant = TestEntities.New<User>(new { FullName = "Tenant", PasswordHash = "hash", IsActive = true, CreatedBy = SentinelActors.System });
        var organization = TestEntities.New<Organization>(new { Name = "Tasks Org", CreatedBy = staff.Id });
        var otherOrganization = TestEntities.New<Organization>(new { Name = "Other Org", CreatedBy = staff.Id });
        var property = TestEntities.New<Property>(new { OrganizationId = organization.Id, Name = "Property A", CreatedBy = staff.Id });
        var otherProperty = TestEntities.New<Property>(new { OrganizationId = otherOrganization.Id, Name = "Other Property", CreatedBy = staff.Id });
        context.AddRange(staff, tenant, organization, otherOrganization, property, otherProperty);

        UtilityService AddService(Property owner, string name, UtilityType type, UtilityBillingMethod method)
        {
            var service = UtilityService.Create(
                owner.Id, type, new UtilityServiceDetails(name, method, "unit", 3_500, IsActive: true), staff.Id);
            context.Add(service);
            return service;
        }

        var electricity = AddService(property, "Electricity", UtilityType.Electricity, UtilityBillingMethod.Metered);
        var water = AddService(property, "Water", UtilityType.Water, UtilityBillingMethod.Metered);
        var internet = AddService(property, "Internet", UtilityType.Internet, UtilityBillingMethod.Fixed);
        var otherElectricity = AddService(otherProperty, "Electricity", UtilityType.Electricity, UtilityBillingMethod.Metered);

        Room AddRoom(Property owner, string roomNumber)
        {
            var room = TestRooms.New(owner.Id, roomNumber, createdBy: staff.Id);
            context.Add(room);
            return room;
        }

        Lease AddLease(
            Room room, Guid organizationId, string leaseCode, LeaseStatus status, DateOnly startDate, DateOnly? endDate,
            Guid? previousLeaseId = null, params UtilityService[] services)
        {
            var lease = Lease.CreateDraft(
                organizationId, room, previousLeaseId, leaseCode, startDate, endDate,
                monthlyRent: 3_000_000, depositAmount: 0,
                [new TenantChange { UserId = tenant.Id, IsRepresentative = true }],
                new Dictionary<Guid, User> { [tenant.Id] = tenant },
                services.Select(s => new LeaseUtilityServiceSelection(s, null, 1)).ToList(), now, staff.Id);
            TestEntities.Set(lease, new { Status = status });
            context.Add(lease);
            return lease;
        }

        var september5 = new DateOnly(2026, 9, 5);
        var orgId = organization.Id;
        var leaseA = AddLease(AddRoom(property, "101"), orgId, "HD-A", LeaseStatus.Active, september5, null,
            services: [electricity, internet, water]);
        TestEntities.Set(leaseA.UtilityServices.Single(s => s.ServiceId == water.Id), new { IsActive = false });
        var leaseB = AddLease(AddRoom(property, "102"), orgId, "HD-B", LeaseStatus.Active, new DateOnly(2026, 9, 20), null,
            services: [electricity]);
        AddLease(AddRoom(property, "103"), orgId, "HD-C", LeaseStatus.Active, December.FirstDay, null, services: [electricity]);
        var leaseD = AddLease(AddRoom(property, "104"), orgId, "HD-D", LeaseStatus.Draft, september5, null, services: [electricity]);
        var leaseF = AddLease(AddRoom(property, "105"), orgId, "HD-F", LeaseStatus.Active, september5, new DateOnly(2026, 12, 31));
        var room106 = AddRoom(property, "106");
        var leaseG = AddLease(room106, orgId, "HD-G", LeaseStatus.Active, september5, new DateOnly(2026, 12, 20));
        AddLease(room106, orgId, "HD-G2", LeaseStatus.Draft, new DateOnly(2026, 12, 21), null, previousLeaseId: leaseG.Id);
        AddLease(AddRoom(otherProperty, "901"), otherOrganization.Id, "HD-X", LeaseStatus.Active, september5, null,
            services: [otherElectricity]);

        context.Add(UtilityReading.Record(
            leaseA.RoomId, electricity.Id, UtilityReadingType.Periodic, new DateOnly(2026, 11, 5), November, latest: null,
            latestPeriodicMonth: null, BilledLeaseResolution.Billed(leaseA.Id), initialPreviousValue: 100, currentValue: 150,
            now, staff.Id));

        var invoiceA = TestEntities.New<Invoice>(new
        {
            leaseA.OrganizationId,
            LeaseId = leaseA.Id,
            InvoiceNumber = "INV-0001",
            BillingMonth = November,
            DueDate = new DateOnly(2026, 11, 15),
            Subtotal = 3_000_000m,
            TotalAmount = 3_000_000m,
            PaidAmount = 0m,
            Status = InvoiceStatus.Overdue,
            CreatedBy = staff.Id
        });
        context.Add(invoiceA);

        await context.SaveChangesAsync();

        _staffId = staff.Id;
        _organizationId = organization.Id;
        _otherOrganizationId = otherOrganization.Id;
        _propertyId = property.Id;
        _otherPropertyId = otherProperty.Id;
        _electricityId = electricity.Id;
        _tenantId = tenant.Id;
        _leaseAId = leaseA.Id;
        _leaseBId = leaseB.Id;
        _leaseDId = leaseD.Id;
        _leaseFId = leaseF.Id;
        _room101Id = leaseA.RoomId;
        _invoiceAId = invoiceA.Id;
    }

    private async Task<(Guid UserId, HttpClient Client)> CreateOrganizationMemberAsync(Guid organizationId, string roleSlug)
    {
        var client = factory.CreateClient();
        var (memberId, email) = await client.RegisterAsync("Organization Member");
        await factory.AddOrganizationMemberAsync(organizationId, memberId, roleSlug);
        await client.LoginAsync(email);
        return (memberId, client);
    }

    private async Task SyncAsync(DateOnly? today = null)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SyncTasksJob>().RunAsync(today ?? SyncDay);
    }

    private async Task<List<TaskItem>> TasksOfAsync(Guid organizationId)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.Tasks.AsNoTracking()
            .Where(t => t.OrganizationId == organizationId)
            .OrderBy(t => t.DueDate)
            .ToListAsync();
    }

    private async Task<PagedResult<TaskResponse>> GetTasksOkAsync(string queryString, HttpClient? client = null)
    {
        var response = await (client ?? _client).GetAsync($"/api/tasks?organizationId={_organizationId}&{queryString}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadDataAsync<PagedResult<TaskResponse>>(response);
    }

    [Fact]
    public async Task Sync_MissingReadings_FollowsTheInvoiceRule()
    {
        await SyncAsync();

        var tasks = (await TasksOfAsync(_organizationId))
            .Where(t => t.Kind == TaskKinds.MissingUtilityReading)
            .ToList();

        Assert.Equal(
            [$"missing-utility-reading:{_leaseBId}:2026-11", $"missing-utility-reading:{_leaseAId}:2026-12"],
            tasks.Select(t => t.SourceKey));
        var taskA = tasks[1];
        Assert.Equal((new DateOnly(2026, 12, 5), _room101Id, TaskEntityTypes.Room),
            (taskA.DueDate!.Value, taskA.RoomId!.Value, taskA.EntityType));
        Assert.Equal("Electricity", taskA.Metadata["services"]);
        Assert.Equal("2026-12-01", taskA.Metadata["readingMonth"]);
        Assert.Equal(SentinelActors.System, taskA.CreatedBy);
    }

    [Fact]
    public async Task Sync_MissingReading_MatchesInvoicePreview()
    {
        await SyncAsync();

        var response = await _client.PostAsJsonAsync("/api/invoices/preview",
            new CreateInvoiceRequest { LeaseId = _leaseBId, BillingMonth = November.FirstDay });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var preview = await ReadDataAsync<InvoicePreviewResponse>(response);
        Assert.Contains(preview.Errors, e => e.Code == InvoiceIssueCode.MissingReading && e.ServiceId == _electricityId);
    }

    [Fact]
    public async Task Sync_OtherOrganization_IsSeparate()
    {
        await SyncAsync();

        // HD-X misses both November and December
        var other = await TasksOfAsync(_otherOrganizationId);
        Assert.Equal(2, other.Count);
        Assert.All(other, t =>
            Assert.Equal((TaskKinds.MissingUtilityReading, _otherPropertyId), (t.Kind, t.PropertyId!.Value)));
    }

    [Fact]
    public async Task Sync_Twice_DoesNotDuplicate()
    {
        await SyncAsync();
        var first = await TasksOfAsync(_organizationId);

        await SyncAsync();

        Assert.Equal(first.Select(t => t.Id), (await TasksOfAsync(_organizationId)).Select(t => t.Id));
    }

    [Fact]
    public async Task Sync_LaterDay_ResolvesWhatNoLongerApplies()
    {
        await SyncAsync();

        // In January the previous month is December: B's November task drops out, B's December one appears
        await SyncAsync(new DateOnly(2027, 1, 10));

        var tasks = await TasksOfAsync(_organizationId);
        var november = tasks.Single(t => t.SourceKey == $"missing-utility-reading:{_leaseBId}:2026-11");
        Assert.Equal(TaskItemStatus.Resolved, november.Status);
        Assert.Null(november.ClosedBy);
        Assert.Contains(tasks, t => t.SourceKey == $"missing-utility-reading:{_leaseBId}:2026-12" && t.IsOpen);
    }

    // An ACTIVE lease that started on the first of last month, with electricity and no reading: its task for the current
    // (real) month is always open. RecordAsync syncs with the real date, so this test cannot use SyncDay.
    private async Task<(Guid RoomId, Guid LeaseId)> SeedLeaseOfCurrentMonthAsync(BillingMonth month)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var electricity = await context.UtilityServices.SingleAsync(s => s.Id == _electricityId);
        var tenant = await context.Users.SingleAsync(u => u.Id == _tenantId);

        var room = TestRooms.New(_propertyId, "201", createdBy: _staffId);
        var lease = Lease.CreateDraft(
            _organizationId, room, previousLeaseId: null, "HD-R", month.AddMonths(-1).FirstDay, endDate: null,
            monthlyRent: 3_000_000, depositAmount: 0,
            [new TenantChange { UserId = tenant.Id, IsRepresentative = true }],
            new Dictionary<Guid, User> { [tenant.Id] = tenant },
            [new LeaseUtilityServiceSelection(electricity, null, 1)], DateTimeOffset.UtcNow, _staffId);
        TestEntities.Set(lease, new { Status = LeaseStatus.Active });
        context.AddRange(room, lease);
        await context.SaveChangesAsync();

        return (room.Id, lease.Id);
    }

    // Period of December: 16/12 – 15/01
    [Theory]
    [InlineData(12, null, false)]
    [InlineData(13, null, true)]
    [InlineData(13, 15, false)]
    [InlineData(13, 16, true)]
    public async Task Sync_LeaseStartedMidMonth_AsksForTheReadingBeforeTheNextPeriod(int day, int? endDay, bool expected)
    {
        var (_, leaseId) = await SeedLeaseOfCurrentMonthAsync(December);
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            TestEntities.Set(await context.Leases.SingleAsync(l => l.Id == leaseId), new
            {
                StartDate = new DateOnly(2026, 11, 16),
                EndDate = endDay is { } end ? new DateOnly(2026, 12, end) : (DateOnly?)null
            });
            await context.SaveChangesAsync();
        }

        await SyncAsync(new DateOnly(2026, 12, day));

        var task = (await TasksOfAsync(_organizationId))
            .SingleOrDefault(t => t.SourceKey == $"missing-utility-reading:{leaseId}:2026-12");
        Assert.Equal(expected ? new DateOnly(2026, 12, 16) : null, task?.DueDate);
    }

    [Theory]
    [InlineData(27, false)]
    [InlineData(28, true)]
    public async Task Sync_PeriodFromTheFirst_ShowsNextMonthWithinTheLeadWindow(int day, bool expected)
    {
        var (_, leaseId) = await SeedLeaseOfCurrentMonthAsync(December);

        await SyncAsync(new DateOnly(2026, 11, day));

        Assert.Equal(expected, (await TasksOfAsync(_organizationId))
            .Any(t => t.SourceKey == $"missing-utility-reading:{leaseId}:2026-12"));
    }

    [Fact]
    public async Task RecordReading_ResolvesTheTaskRightAway()
    {
        var month = BillingMonth.Of(Today);
        var (roomId, leaseId) = await SeedLeaseOfCurrentMonthAsync(month);
        var sourceKey = $"missing-utility-reading:{leaseId}:{month}";
        await SyncAsync(Today);
        Assert.Contains(await TasksOfAsync(_organizationId), t => t.SourceKey == sourceKey && t.IsOpen);

        var response = await _client.PostAsJsonAsync($"/api/rooms/{roomId}/utility-readings", new RecordRoomUtilityReadingsRequest
        {
            Type = UtilityReadingType.Periodic,
            ReadingMonth = month.FirstDay,
            Items = [new RecordRoomUtilityReadingItemRequest { ServiceId = _electricityId, PreviousValue = 0, CurrentValue = 50 }]
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var task = (await TasksOfAsync(_organizationId)).Single(t => t.SourceKey == sourceKey);
        Assert.Equal(TaskItemStatus.Resolved, task.Status);
        Assert.Equal(SentinelActors.System, task.UpdatedBy);
    }

    [Fact]
    public async Task CancelInvoice_ResolvesTheTaskRightAway()
    {
        await SyncAsync();
        Assert.Contains(await TasksOfAsync(_organizationId), t => t.Kind == TaskKinds.OverdueInvoice && t.IsOpen);

        var response = await _client.PostAsJsonAsync(
            $"/api/invoices/{_invoiceAId}/cancel", new CancelInvoiceRequest { Reason = "Issued by mistake" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var task = Assert.Single(await TasksOfAsync(_organizationId), t => t.Kind == TaskKinds.OverdueInvoice);
        Assert.Equal(TaskItemStatus.Resolved, task.Status);
        Assert.Equal(SentinelActors.System, task.UpdatedBy);
    }

    [Fact]
    public async Task PayInvoiceInFull_ResolvesTheTaskRightAway_AndVoidReopensIt()
    {
        await SyncAsync();

        var paymentId = await RecordConfirmedPaymentInFullAsync(_invoiceAId);
        Assert.DoesNotContain(await TasksOfAsync(_organizationId), t => t.Kind == TaskKinds.OverdueInvoice && t.IsOpen);

        var voided = await _client.PostAsJsonAsync(
            $"/api/payments/{paymentId}/void", new VoidPaymentRequest { Reason = "Bounced" });

        Assert.Equal(HttpStatusCode.OK, voided.StatusCode);
        var tasks = (await TasksOfAsync(_organizationId)).Where(t => t.Kind == TaskKinds.OverdueInvoice).ToList();
        Assert.Single(tasks, t => t.IsOpen);
        Assert.Single(tasks, t => t.Status == TaskItemStatus.Resolved);
    }

    [Fact]
    public async Task CreateRenewal_ResolvesTheExpiringLeaseTaskRightAway_AndDeletingItReopensIt()
    {
        await SyncAsync();
        Assert.Contains(await TasksOfAsync(_organizationId), t => t.Kind == TaskKinds.ExpiringLease && t.IsOpen);

        var created = await _client.PostAsJsonAsync("/api/leases", new CreateLeaseRequest
        {
            RoomId = await RoomOfLeaseAsync(_leaseFId),
            PreviousLeaseId = _leaseFId,
            StartDate = new DateOnly(2027, 1, 1),
            MonthlyRent = 3_000_000,
            DepositAmount = 0
        });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.DoesNotContain(await TasksOfAsync(_organizationId), t => t.Kind == TaskKinds.ExpiringLease && t.IsOpen);

        var renewal = await ReadDataAsync<LeaseResponse>(created);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/leases/{renewal.Id}")).StatusCode);
        Assert.Contains(await TasksOfAsync(_organizationId), t => t.Kind == TaskKinds.ExpiringLease && t.IsOpen);
    }

    // RecordAsync refreshes the late fee first: pay what the invoice asks after that, not the seeded 3.000.000
    private async Task<Guid> RecordConfirmedPaymentInFullAsync(Guid invoiceId)
    {
        var invoice = await ReadDataAsync<InvoiceDetailResponse>(await _client.GetAsync($"/api/invoices/{invoiceId}"));
        var response = await _client.PostAsJsonAsync($"/api/invoices/{invoiceId}/payments", new RecordPaymentRequest
        {
            Amount = invoice.TotalAmount - invoice.PaidAmount,
            Method = PaymentMethod.Cash,
            PaymentDate = DateTimeOffset.UtcNow,
            Confirm = true
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadDataAsync<PaymentResponse>(response)).Id;
    }

    private async Task<Guid> RoomOfLeaseAsync(Guid leaseId)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await context.Leases.Where(l => l.Id == leaseId).Select(l => l.RoomId).SingleAsync();
    }

    [Fact]
    public async Task Sync_OverdueInvoiceAndExpiringLease()
    {
        await SyncAsync();

        var tasks = await TasksOfAsync(_organizationId);

        var invoice = Assert.Single(tasks, t => t.Kind == TaskKinds.OverdueInvoice);
        Assert.Equal((_invoiceAId, new DateOnly(2026, 11, 15), TaskPriority.High),
            (invoice.EntityId!.Value, invoice.DueDate!.Value, invoice.Priority));
        Assert.Equal("3000000", invoice.Metadata["outstandingAmount"]);

        // HD-G ends sooner but already has its renewal (HD-G2)
        var lease = Assert.Single(tasks, t => t.Kind == TaskKinds.ExpiringLease);
        Assert.Equal((_leaseFId, new DateOnly(2026, 12, 31)), (lease.EntityId!.Value, lease.DueDate!.Value));
    }

    [Fact]
    public async Task Sync_DraftLeasePastItsStartDate_AsksToActivateIt()
    {
        await SyncAsync();

        // HD-G2, the renewal of HD-G, only starts on 21/12
        var task = Assert.Single(await TasksOfAsync(_organizationId), t => t.Kind == TaskKinds.UnactivatedLease);
        Assert.Equal((new DateOnly(2026, 9, 5), TaskPriority.High, TaskEntityTypes.Lease),
            (task.DueDate!.Value, task.Priority, task.EntityType));
        Assert.Equal("HD-D", task.Metadata["leaseCode"]);

        await SyncAsync(new DateOnly(2026, 12, 21));

        Assert.Equal(
            ["HD-D", "HD-G2"],
            (await TasksOfAsync(_organizationId))
                .Where(t => t.Kind == TaskKinds.UnactivatedLease && t.IsOpen)
                .Select(t => t.Metadata["leaseCode"]));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task CreateDraftLease_OpensTheTaskOnceTheStartDateIsReached(int startsInDays, bool expected)
    {
        var lease = await CreateDraftLeaseAsync(Today.AddDays(startsInDays));

        Assert.Equal(expected, await HasOpenActivationTaskAsync(lease.Id));
    }

    [Fact]
    public async Task ActivateLease_ResolvesTheActivationTaskRightAway()
    {
        var lease = await CreateDraftLeaseAsync(Today);

        var response = await _client.PostAsync($"/api/leases/{lease.Id}/activate", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await HasOpenActivationTaskAsync(lease.Id));
    }

    [Fact]
    public async Task RescheduleDraftLease_ResolvesTheActivationTaskRightAway()
    {
        var lease = await CreateDraftLeaseAsync(Today);

        var response = await _client.PatchAsJsonAsync(
            $"/api/leases/{lease.Id}", new UpdateLeaseRequest { StartDate = Today.AddDays(7) });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await HasOpenActivationTaskAsync(lease.Id));
    }

    [Fact]
    public async Task DeleteDraftLease_ResolvesTheActivationTaskRightAway()
    {
        var lease = await CreateDraftLeaseAsync(Today);

        var response = await _client.DeleteAsync($"/api/leases/{lease.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(await HasOpenActivationTaskAsync(lease.Id));
    }

    private async Task<LeaseResponse> CreateDraftLeaseAsync(DateOnly startDate)
    {
        var response = await _client.PostAsJsonAsync("/api/leases", new CreateLeaseRequest
        {
            RoomId = await RoomOfLeaseAsync(_leaseDId),
            StartDate = startDate,
            MonthlyRent = 3_000_000,
            DepositAmount = 0,
            Tenants = [new CreateLeaseTenantRequest { UserId = _tenantId, IsRepresentative = true }]
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadDataAsync<LeaseResponse>(response);
    }

    private async Task<bool> HasOpenActivationTaskAsync(Guid leaseId) =>
        (await TasksOfAsync(_organizationId))
            .Any(t => t.Kind == TaskKinds.UnactivatedLease && t.EntityId == leaseId && t.IsOpen);

    [Fact]
    public async Task Sync_InvoiceNoLongerOverdue_Resolves()
    {
        await SyncAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var invoice = await context.Invoices.SingleAsync(i => i.Id == _invoiceAId);
            TestEntities.Set(invoice, new { Status = InvoiceStatus.Paid, PaidAmount = 3_000_000m });
            await context.SaveChangesAsync();
        }

        await SyncAsync();

        var task = Assert.Single(await TasksOfAsync(_organizationId), t => t.Kind == TaskKinds.OverdueInvoice);
        Assert.Equal(TaskItemStatus.Resolved, task.Status);
    }

    [Fact]
    public async Task List_DefaultsToOpenTasksByDueDate()
    {
        await SyncAsync();

        var tasks = await GetTasksOkAsync("");

        Assert.Equal(
            [
                TaskKinds.UnactivatedLease, TaskKinds.OverdueInvoice, TaskKinds.MissingUtilityReading,
                TaskKinds.MissingUtilityReading, TaskKinds.ExpiringLease
            ],
            tasks.Items.Select(t => t.Kind));
        var reading = tasks.Items[3];
        Assert.Equal(("101", "Property A", TaskSource.System), (reading.RoomNumber, reading.PropertyName, reading.Source));
        Assert.True(tasks.Items[0].IsOverdue);
    }

    [Fact]
    public async Task List_FiltersByKind()
    {
        await SyncAsync();

        var tasks = await GetTasksOkAsync($"kind={TaskKinds.MissingUtilityReading}");

        Assert.Equal(2, tasks.TotalItems);
        Assert.All(tasks.Items, t => Assert.Equal(TaskKinds.MissingUtilityReading, t.Kind));
    }

    [Fact]
    public async Task List_FiltersByAssigneeAndSearch()
    {
        var (memberId, member) = await CreateOrganizationMemberAsync(_organizationId, RoleSlugs.OrganizationStaff);
        var assigned = await CreateManualOkAsync(new CreateTaskRequest { Title = "Fix the water pump", AssigneeId = memberId });
        var unassigned = await CreateManualOkAsync(new CreateTaskRequest { Title = "Paint 100% of the gate" });

        async Task<IEnumerable<Guid>> IdsAsync(string queryString, HttpClient? client = null) =>
            (await GetTasksOkAsync(queryString, client)).Items.Select(t => t.Id);

        Assert.Equal([assigned.Id], await IdsAsync($"assigneeId={memberId}"));
        Assert.Equal([assigned.Id], await IdsAsync("assignedToMe=true", member));
        Assert.Empty(await IdsAsync("assignedToMe=true"));
        Assert.Equal([assigned.Id], await IdsAsync("search=WATER"));
        Assert.Equal([unassigned.Id], await IdsAsync("search=%25"));
    }

    [Fact]
    public async Task List_UnknownKind_Returns400()
    {
        var response = await _client.GetAsync($"/api/tasks?organizationId={_organizationId}&kind=nope");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Summary_CountsOpenTasks()
    {
        await SyncAsync();
        var dueDates = new[]
        {
            new DateOnly(2026, 9, 5), new DateOnly(2026, 11, 15), new DateOnly(2026, 11, 20), new DateOnly(2026, 12, 5),
            new DateOnly(2026, 12, 31)
        };

        var response = await _client.GetAsync($"/api/tasks/summary?organizationId={_organizationId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var summary = await ReadDataAsync<TaskSummaryResponse>(response);
        Assert.Equal(5, summary.Open);
        Assert.Equal(dueDates.Count(d => d < Today), summary.Overdue);
        Assert.Equal(dueDates.Count(d => d == Today), summary.DueToday);
        Assert.Equal(0, summary.AssignedToMe);
        Assert.Equal(2, summary.ByKind[TaskKinds.MissingUtilityReading]);
    }

    [Fact]
    public async Task Get_ReturnsHistory()
    {
        await SyncAsync();
        var id = (await GetTasksOkAsync("")).Items[0].Id;

        var response = await _client.GetAsync($"/api/tasks/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var task = await ReadDataAsync<TaskDetailResponse>(response);
        var history = Assert.Single(task.StatusHistories);
        Assert.Equal((TaskItemStatus.Open, (Guid?)null), (history.NewStatus, history.ChangedBy));
    }

    [Fact]
    public async Task OtherOrganizationMember_Returns404()
    {
        await SyncAsync();
        var id = (await GetTasksOkAsync("")).Items[0].Id;
        var (_, outsider) = await CreateOrganizationMemberAsync(_otherOrganizationId, RoleSlugs.OrganizationStaff);

        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/tasks/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await outsider.GetAsync($"/api/tasks?organizationId={_organizationId}")).StatusCode);
    }

    [Fact]
    public async Task OrganizationStaff_SeesTheOrganizationTasks()
    {
        await SyncAsync();
        var (_, staff) = await CreateOrganizationMemberAsync(_organizationId, RoleSlugs.OrganizationStaff);

        Assert.Equal(5, (await GetTasksOkAsync("", staff)).TotalItems);
    }

    private async Task<TaskDetailResponse> CreateManualOkAsync(CreateTaskRequest request)
    {
        var response = await _client.PostAsJsonAsync("/api/tasks", request with { OrganizationId = _organizationId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadDataAsync<TaskDetailResponse>(response);
    }

    private async Task<TaskResponse> SystemTaskAsync(string kind)
    {
        await SyncAsync();
        return (await GetTasksOkAsync($"kind={kind}")).Items[0];
    }

    [Fact]
    public async Task Create_Manual_Returns201()
    {
        var (memberId, _) = await CreateOrganizationMemberAsync(_organizationId, RoleSlugs.OrganizationStaff);

        var task = await CreateManualOkAsync(new CreateTaskRequest
        {
            Title = "  Fix the water pump  ",
            PropertyId = _propertyId,
            Priority = TaskPriority.High,
            DueDate = new DateOnly(2026, 12, 20),
            AssigneeId = memberId
        });

        Assert.Equal(("Fix the water pump", TaskKinds.Manual, TaskSource.Manual, TaskItemStatus.Open),
            (task.Title, task.Kind, task.Source, task.Status));
        Assert.Equal((memberId, "Property A"), (task.Assignee!.Id, task.PropertyName));
    }

    [Fact]
    public async Task Writes_MemberOfAnotherOrganization_Return404AndChangeNothing()
    {
        var task = await CreateManualOkAsync(new CreateTaskRequest { Title = "Paint the gate" });
        var (_, outsider) = await CreateOrganizationMemberAsync(_otherOrganizationId, RoleSlugs.OrganizationAdmin);
        var url = $"/api/tasks/{task.Id}";

        var create = await outsider.PostAsJsonAsync(
            "/api/tasks", new CreateTaskRequest { OrganizationId = _organizationId, Title = "Not yours" });
        var update = await outsider.PatchAsJsonAsync(url, new UpdateTaskRequest { Title = "Mine now" });
        var start = await outsider.PostAsync($"{url}/start", null);
        var complete = await outsider.PostAsync($"{url}/complete", null);
        var cancel = await outsider.PostAsJsonAsync($"{url}/cancel", new CancelTaskRequest { Reason = "Not needed" });

        Assert.All([create, update, start, complete, cancel], r => Assert.Equal(HttpStatusCode.NotFound, r.StatusCode));
        var remaining = Assert.Single(await TasksOfAsync(_organizationId));
        Assert.Equal(("Paint the gate", TaskItemStatus.Open), (remaining.Title, remaining.Status));
    }

    [Fact]
    public async Task Create_LowPriority_IsStoredAsLow()
    {
        // Low is the enum's CLR default: a column default on priority would turn it into NORMAL
        var task = await CreateManualOkAsync(new CreateTaskRequest { Title = "Tidy the storeroom", Priority = TaskPriority.Low });

        Assert.Equal(TaskPriority.Low, task.Priority);
    }

    [Fact]
    public async Task Create_AssigneeOutsideTheOrganization_Returns400()
    {
        var (outsiderId, _) = await CreateOrganizationMemberAsync(_otherOrganizationId, RoleSlugs.OrganizationStaff);

        var response = await _client.PostAsJsonAsync("/api/tasks",
            new CreateTaskRequest { OrganizationId = _organizationId, Title = "Fix", AssigneeId = outsiderId });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Create_RoomOfAnotherProperty_Returns404()
    {
        Guid secondPropertyId;
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var secondProperty = TestEntities.New<Property>(new { OrganizationId = _organizationId, Name = "Property B", CreatedBy = _staffId });
            context.Add(secondProperty);
            await context.SaveChangesAsync();
            secondPropertyId = secondProperty.Id;
        }

        var response = await _client.PostAsJsonAsync("/api/tasks",
            new CreateTaskRequest { OrganizationId = _organizationId, Title = "Fix", PropertyId = secondPropertyId, RoomId = _room101Id });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Create_PropertyOfAnotherOrganization_Returns404()
    {
        var response = await _client.PostAsJsonAsync("/api/tasks",
            new CreateTaskRequest { OrganizationId = _organizationId, Title = "Fix", PropertyId = _otherPropertyId });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Create_RoomWithoutProperty_Returns400()
    {
        var response = await _client.PostAsJsonAsync("/api/tasks",
            new CreateTaskRequest { OrganizationId = _organizationId, Title = "Fix", RoomId = _room101Id });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Update_SystemTitle_Returns400()
    {
        var task = await SystemTaskAsync(TaskKinds.ExpiringLease);

        var response = await _client.PatchAsJsonAsync($"/api/tasks/{task.Id}", new UpdateTaskRequest { Title = "Mine now" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Update_SystemTask_AssignAndSnooze()
    {
        var task = await SystemTaskAsync(TaskKinds.ExpiringLease);
        var (memberId, _) = await CreateOrganizationMemberAsync(_organizationId, RoleSlugs.OrganizationAdmin);

        var response = await _client.PatchAsJsonAsync($"/api/tasks/{task.Id}", new UpdateTaskRequest
        {
            AssigneeId = memberId,
            Priority = TaskPriority.Urgent,
            SnoozedUntil = Today.AddDays(3)
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await ReadDataAsync<TaskDetailResponse>(response);
        Assert.Equal((memberId, TaskPriority.Urgent), (updated.Assignee!.Id, updated.Priority));
        Assert.DoesNotContain((await GetTasksOkAsync("")).Items, t => t.Id == task.Id);
        Assert.Contains((await GetTasksOkAsync("includeSnoozed=true")).Items, t => t.Id == task.Id);

        // The sync refreshes the task without undoing what staff changed
        await SyncAsync();
        var afterSync = await ReadDataAsync<TaskDetailResponse>(await _client.GetAsync($"/api/tasks/{task.Id}"));
        Assert.Equal((memberId, TaskPriority.Urgent), (afterSync.Assignee!.Id, afterSync.Priority));
    }

    [Fact]
    public async Task SystemTask_CanStartButNotComplete()
    {
        var task = await SystemTaskAsync(TaskKinds.OverdueInvoice);

        var started = await _client.PostAsync($"/api/tasks/{task.Id}/start", null);
        var completed = await _client.PostAsync($"/api/tasks/{task.Id}/complete", null);

        Assert.Equal(HttpStatusCode.OK, started.StatusCode);
        Assert.Equal(TaskItemStatus.InProgress, (await ReadDataAsync<TaskDetailResponse>(started)).Status);
        Assert.Equal(HttpStatusCode.Conflict, completed.StatusCode);
    }

    [Fact]
    public async Task ManualTask_Complete_ThenClosed()
    {
        var task = await CreateManualOkAsync(new CreateTaskRequest { Title = "Buy light bulbs" });

        var completed = await _client.PostAsync($"/api/tasks/{task.Id}/complete", null);
        var again = await _client.PostAsync($"/api/tasks/{task.Id}/complete", null);

        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        var done = await ReadDataAsync<TaskDetailResponse>(completed);
        Assert.Equal(TaskItemStatus.Done, done.Status);
        Assert.NotNull(done.ClosedAt);
        Assert.Equal(2, done.StatusHistories.Count);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.DoesNotContain((await GetTasksOkAsync("")).Items, t => t.Id == task.Id);
        Assert.Contains((await GetTasksOkAsync("status=done")).Items, t => t.Id == task.Id);
    }

    [Fact]
    public async Task ManualTask_Cancel_RecordsTheReason()
    {
        var task = await CreateManualOkAsync(new CreateTaskRequest { Title = "Paint the gate" });

        var response = await _client.PostAsJsonAsync($"/api/tasks/{task.Id}/cancel", new CancelTaskRequest { Reason = "Owner said no" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cancelled = await ReadDataAsync<TaskDetailResponse>(response);
        Assert.Equal(TaskItemStatus.Cancelled, cancelled.Status);
        Assert.Equal("Owner said no", cancelled.StatusHistories.Last().Reason);
    }

    [Fact]
    public async Task Cancel_WithoutReason_Returns400()
    {
        var task = await CreateManualOkAsync(new CreateTaskRequest { Title = "Paint the gate" });

        var response = await _client.PostAsJsonAsync($"/api/tasks/{task.Id}/cancel", new CancelTaskRequest { Reason = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Sync_OverdueInvoiceOfADeletedRoom_StaysOpen()
    {
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var room = await context.Rooms.SingleAsync(r => r.Id == _room101Id);
            TestEntities.Set(room, new { DeletedAt = DateTimeOffset.UtcNow, DeletedBy = _staffId });
            await context.SaveChangesAsync();
        }

        await SyncAsync();

        var task = Assert.Single(await TasksOfAsync(_organizationId), t => t.Kind == TaskKinds.OverdueInvoice);
        Assert.Equal((_invoiceAId, TaskItemStatus.Open), (task.EntityId!.Value, task.Status));
    }

    [Fact]
    public async Task Create_DeactivatedAssignee_Returns400()
    {
        var (memberId, _) = await CreateOrganizationMemberAsync(_organizationId, RoleSlugs.OrganizationStaff);
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var member = await context.Users.SingleAsync(u => u.Id == memberId);
            TestEntities.Set(member, new { IsActive = false });
            await context.SaveChangesAsync();
        }

        var response = await _client.PostAsJsonAsync("/api/tasks",
            new CreateTaskRequest { OrganizationId = _organizationId, Title = "Fix", AssigneeId = memberId });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RecordMoveInReading_LeavesTheMissingReadingTaskOpen()
    {
        var month = BillingMonth.Of(Today);
        var (roomId, leaseId) = await SeedLeaseOfCurrentMonthAsync(month);
        var sourceKey = $"missing-utility-reading:{leaseId}:{month}";
        await SyncAsync(Today);

        var response = await _client.PostAsJsonAsync($"/api/rooms/{roomId}/utility-readings", new RecordRoomUtilityReadingsRequest
        {
            Type = UtilityReadingType.MoveIn,
            Items = [new RecordRoomUtilityReadingItemRequest { ServiceId = _electricityId, PreviousValue = 0, CurrentValue = 5 }]
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Contains(await TasksOfAsync(_organizationId), t => t.SourceKey == sourceKey && t.IsOpen);
    }
}
