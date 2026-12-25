using Moq;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Invoices;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Services;

public class InvoiceGenerationServiceTests
{
    private static readonly BillingMonth June = BillingMonth.FromFirstDay(new DateOnly(2026, 6, 1));

    private readonly Mock<IPropertyRepository> _propertyRepository = new();
    private readonly Mock<ILeaseRepository> _leaseRepository = new();
    private readonly Mock<IInvoiceQueries> _invoiceQueries = new();
    private readonly Mock<IInvoiceGenerator> _invoiceGenerator = new();
    private readonly Mock<IOrganizationScopeAccessor> _organizationScopeAccessor = new();
    private readonly Mock<ICurrentUserAccessor> _currentUserAccessor = new();
    private readonly Mock<ICurrentOrganizationAccessor> _currentOrganizationAccessor = new();
    private readonly User _actor = TestEntities.New<User>(new
    {
        Email = "actor@test.com",
        PasswordHash = "hashed-password",
        FullName = "Actor",
        CreatedBy = SentinelActors.System
    });
    private readonly InvoiceGenerationService _service;

    public InvoiceGenerationServiceTests()
    {
        _currentUserAccessor.SetupGet(a => a.RequiredUser).Returns(_actor);

        _service = new InvoiceGenerationService(
            _propertyRepository.Object,
            _leaseRepository.Object,
            _invoiceQueries.Object,
            _invoiceGenerator.Object,
            _organizationScopeAccessor.Object,
            _currentUserAccessor.Object,
            _currentOrganizationAccessor.Object,
            Mock.Of<ITaskSynchronizer>());

        _invoiceQueries
            .Setup(q => q.GetGenerationRunAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => _runs.TryGetValue(id, out var run) ? ResponseOf(run) : null);
    }

    private readonly Dictionary<Guid, InvoiceGenerationRun> _runs = [];

    private static InvoiceGenerationRunResponse ResponseOf(InvoiceGenerationRun run) => new()
    {
        Id = run.Id,
        OrganizationId = run.OrganizationId,
        PropertyId = run.PropertyId,
        BillingMonth = run.BillingMonth.FirstDay,
        TriggeredBy = run.TriggeredBy,
        StartedAt = run.StartedAt,
        FinishedAt = run.FinishedAt,
        CreatedCount = run.CreatedCount,
        SkippedCount = run.SkippedCount,
        Skipped = []
    };

    private static OrganizationScope Unrestricted() => new() { IsUnrestricted = true, OrganizationIds = new HashSet<Guid>() };

    private static OrganizationScope Restricted(params Guid[] organizationIds) =>
        new() { IsUnrestricted = false, OrganizationIds = organizationIds.ToHashSet() };

    private void SetupScope(string action, OrganizationScope scope) =>
        _organizationScopeAccessor
            .Setup(a => a.GetScopeAsync(PermissionResources.Invoice, action, It.IsAny<CancellationToken>()))
            .ReturnsAsync(scope);

    // A run the generator saved: the read model finds it
    private InvoiceGenerationRun NewRun(Guid organizationId, Guid? propertyId, Guid? triggeredBy = null)
    {
        var run = InvoiceGenerationRun.Record(
            organizationId,
            propertyId,
            June,
            triggeredBy ?? Guid.NewGuid(),
            new DateTimeOffset(2026, 6, 5, 3, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 6, 5, 3, 0, 2, TimeSpan.Zero),
            createdCount: 2,
            [
                new InvoiceGenerationSkip(
                    Guid.NewGuid(),
                    "HD-001",
                    "101",
                    [new InvoiceGenerationSkipReason("missingReading", "No Electricity reading has been recorded for 2026-06")])
            ]);
        _runs[run.Id] = run;
        return run;
    }

    private static GenerateInvoicesRequest Request() => new() { BillingMonth = June.FirstDay };

    private void SetupProperty(Guid propertyId, Guid organizationId) =>
        _propertyRepository
            .Setup(r => r.GetOrganizationIdAsync(propertyId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organizationId);

    [Fact]
    public async Task GenerateForPropertyAsync_UnknownProperty_ThrowsNotFoundWithoutListing()
    {
        var propertyId = Guid.NewGuid();

        var ex = await Assert.ThrowsAsync<AppNotFoundException>(() => _service.GenerateForPropertyAsync(propertyId, Request()));

        Assert.Equal(NotFoundMessages.Property(propertyId), ex.Message);
        _leaseRepository.Verify(
            r => r.ListToBillByPropertyAsync(It.IsAny<Guid>(), It.IsAny<BillingMonth>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GenerateForPropertyAsync_PropertyOfAnotherOrganization_ThrowsNotFoundWithoutListing()
    {
        var propertyId = Guid.NewGuid();
        SetupProperty(propertyId, Guid.NewGuid());
        SetupScope(PermissionActions.Create, Restricted(Guid.NewGuid()));

        var ex = await Assert.ThrowsAsync<AppNotFoundException>(() => _service.GenerateForPropertyAsync(propertyId, Request()));

        Assert.Equal(NotFoundMessages.Property(propertyId), ex.Message);
        _leaseRepository.Verify(
            r => r.ListToBillByPropertyAsync(It.IsAny<Guid>(), It.IsAny<BillingMonth>(), It.IsAny<CancellationToken>()), Times.Never);
        _invoiceGenerator.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GenerateForPropertyAsync_GeneratesTheLeasesOfThePropertyAsTheCurrentUser()
    {
        var organizationId = Guid.NewGuid();
        var propertyId = Guid.NewGuid();
        SetupProperty(propertyId, organizationId);
        SetupScope(PermissionActions.Create, Restricted(organizationId));
        var leases = new List<Lease> { TestLeases.Active(new DateOnly(2026, 5, 1)) };
        _leaseRepository
            .Setup(r => r.ListToBillByPropertyAsync(propertyId, June, It.IsAny<CancellationToken>()))
            .ReturnsAsync(leases);
        var run = NewRun(organizationId, propertyId, _actor.Id);
        _invoiceGenerator
            .Setup(g => g.GenerateAllAsync(
                organizationId, propertyId, June, It.IsAny<DateOnly>(), leases, _actor.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(run);

        var response = await _service.GenerateForPropertyAsync(propertyId, Request());

        Assert.Equal(run.Id, response.Id);
        Assert.Equal(_actor.Id, response.TriggeredBy);
        _invoiceQueries.Verify(q => q.GetGenerationRunAsync(run.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    // "Today" (due dates, proration) is the UTC date, whatever month is billed
    [Fact]
    public async Task GenerateForPropertyAsync_PassesTheUtcDateAsToday()
    {
        var organizationId = Guid.NewGuid();
        var propertyId = Guid.NewGuid();
        SetupProperty(propertyId, organizationId);
        SetupScope(PermissionActions.Create, Unrestricted());
        _leaseRepository
            .Setup(r => r.ListToBillByPropertyAsync(propertyId, June, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _invoiceGenerator
            .Setup(g => g.GenerateAllAsync(
                It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<BillingMonth>(), It.IsAny<DateOnly>(),
                It.IsAny<IReadOnlyList<Lease>>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(NewRun(organizationId, propertyId));

        var before = DateOnly.FromDateTime(DateTime.UtcNow);

        await _service.GenerateForPropertyAsync(propertyId, Request());

        var after = DateOnly.FromDateTime(DateTime.UtcNow);
        _invoiceGenerator.Verify(g => g.GenerateAllAsync(
            organizationId, propertyId, June, It.Is<DateOnly>(d => d >= before && d <= after),
            It.IsAny<IReadOnlyList<Lease>>(), _actor.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    // The run is recorded even when nothing is due: staff see that the click did happen
    [Fact]
    public async Task GenerateForPropertyAsync_NoLeasesToBill_StillGeneratesARun()
    {
        var organizationId = Guid.NewGuid();
        var propertyId = Guid.NewGuid();
        SetupProperty(propertyId, organizationId);
        SetupScope(PermissionActions.Create, Unrestricted());
        _leaseRepository
            .Setup(r => r.ListToBillByPropertyAsync(propertyId, June, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _invoiceGenerator
            .Setup(g => g.GenerateAllAsync(
                organizationId, propertyId, June, It.IsAny<DateOnly>(),
                It.Is<IReadOnlyList<Lease>>(l => l.Count == 0), _actor.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(NewRun(organizationId, propertyId));

        var response = await _service.GenerateForPropertyAsync(propertyId, Request());

        Assert.Equal(organizationId, response.OrganizationId);
    }

    private sealed record SearchCall(Guid? OrganizationId, IReadOnlySet<Guid>? AllowedOrganizationIds);

    private SearchCall? _search;
    private InvoiceGenerationRunListQuery? _searchQuery;

    private void SetupSearchReturns() =>
        SetupSearchReturns(new PagedResult<InvoiceGenerationRunResponse> { Items = [], Page = 1, PageSize = 20, TotalItems = 0 });

    private void SetupSearchReturns(PagedResult<InvoiceGenerationRunResponse> result) =>
        _invoiceQueries
            .Setup(q => q.SearchGenerationRunsAsync(
                It.IsAny<InvoiceGenerationRunListQuery>(), It.IsAny<Guid?>(), It.IsAny<IReadOnlySet<Guid>?>(),
                It.IsAny<CancellationToken>()))
            .Callback((InvoiceGenerationRunListQuery query, Guid? organizationId, IReadOnlySet<Guid>? allowed, CancellationToken _) =>
            {
                _search = new SearchCall(organizationId, allowed);
                _searchQuery = query;
            })
            .ReturnsAsync(result);

    [Fact]
    public async Task GetRunsAsync_RestrictedWithoutOrganization_SearchesOnlyAllowedOrganizations()
    {
        var allowed = Guid.NewGuid();
        SetupScope(PermissionActions.Read, Restricted(allowed));
        SetupSearchReturns();

        await _service.GetRunsAsync(new InvoiceGenerationRunListQuery());

        Assert.Null(_search!.OrganizationId);
        Assert.Equal([allowed], _search.AllowedOrganizationIds!);
    }

    [Fact]
    public async Task GetRunsAsync_UnrestrictedWithoutOrganization_SearchesEveryOrganization()
    {
        SetupScope(PermissionActions.Read, Unrestricted());
        SetupSearchReturns();

        await _service.GetRunsAsync(new InvoiceGenerationRunListQuery());

        Assert.Equal(new SearchCall(null, null), _search);
    }

    [Fact]
    public async Task GetRunsAsync_UnrestrictedWithOrganization_SearchesThatOrganizationOnly()
    {
        var organizationId = Guid.NewGuid();
        SetupScope(PermissionActions.Read, Unrestricted());
        SetupSearchReturns();

        await _service.GetRunsAsync(new InvoiceGenerationRunListQuery { OrganizationId = organizationId });

        Assert.Equal(new SearchCall(organizationId, null), _search);
    }

    [Fact]
    public async Task GetRunsAsync_OrganizationNotInScope_ThrowsNotFoundWithoutSearching()
    {
        var organizationId = Guid.NewGuid();
        SetupScope(PermissionActions.Read, Restricted(Guid.NewGuid()));

        var ex = await Assert.ThrowsAsync<AppNotFoundException>(
            () => _service.GetRunsAsync(new InvoiceGenerationRunListQuery { OrganizationId = organizationId }));

        Assert.Equal(NotFoundMessages.Organization(organizationId), ex.Message);
        Assert.Null(_search);
    }

    [Fact]
    public async Task GetRunsAsync_NoOrganizationInQuery_FallsBackToCurrentOrganizationHeader()
    {
        var organizationId = Guid.NewGuid();
        _currentOrganizationAccessor.SetupGet(a => a.OrganizationId).Returns(organizationId);
        SetupScope(PermissionActions.Read, Restricted(organizationId));
        SetupSearchReturns();

        await _service.GetRunsAsync(new InvoiceGenerationRunListQuery());

        Assert.Equal(new SearchCall(organizationId, null), _search);
    }

    [Fact]
    public async Task GetRunsAsync_OrganizationInQuery_WinsOverTheHeader()
    {
        var queried = Guid.NewGuid();
        _currentOrganizationAccessor.SetupGet(a => a.OrganizationId).Returns(Guid.NewGuid());
        SetupScope(PermissionActions.Read, Restricted(queried));
        SetupSearchReturns();

        await _service.GetRunsAsync(new InvoiceGenerationRunListQuery { OrganizationId = queried });

        Assert.Equal(queried, _search!.OrganizationId);
    }

    // The header names an organization outside the caller's scope: 404, not a silent fallback to every organization
    [Fact]
    public async Task GetRunsAsync_HeaderOrganizationNotInScope_ThrowsNotFound()
    {
        _currentOrganizationAccessor.SetupGet(a => a.OrganizationId).Returns(Guid.NewGuid());
        SetupScope(PermissionActions.Read, Restricted(Guid.NewGuid()));

        await Assert.ThrowsAsync<AppNotFoundException>(() => _service.GetRunsAsync(new InvoiceGenerationRunListQuery()));

        Assert.Null(_search);
    }

    [Fact]
    public async Task GetRunsAsync_PassesTheQueryToTheReadModelAndReturnsItsPage()
    {
        SetupScope(PermissionActions.Read, Unrestricted());
        var page = new PagedResult<InvoiceGenerationRunResponse> { Items = [], Page = 3, PageSize = 1, TotalItems = 7 };
        SetupSearchReturns(page);
        var query = new InvoiceGenerationRunListQuery { PropertyId = Guid.NewGuid(), BillingMonth = June.FirstDay, Page = 3, PageSize = 1 };

        var result = await _service.GetRunsAsync(query);

        Assert.Same(page, result);
        Assert.Same(query, _searchQuery);
    }
}
