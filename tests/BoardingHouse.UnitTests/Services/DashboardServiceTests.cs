using Moq;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.DTOs.Dashboard;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Properties;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Services;

public class DashboardServiceTests
{
    private readonly Mock<IDashboardQueries> _queries = new();
    private readonly Mock<IPropertyRepository> _propertyRepository = new();
    private readonly Mock<IOrganizationScopeAccessor> _organizationScopeAccessor = new();
    private readonly Mock<ICurrentOrganizationAccessor> _currentOrganizationAccessor = new();
    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly DashboardService _service;

    private static BillingMonth CurrentMonth => BillingMonth.Of(DateOnly.FromDateTime(DateTime.UtcNow));

    public DashboardServiceTests()
    {
        _organizationScopeAccessor
            .Setup(a => a.GetScopeAsync(PermissionResources.Dashboard, PermissionActions.Read, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrganizationScope { IsUnrestricted = false, OrganizationIds = new HashSet<Guid> { _organizationId } });

        _service = new DashboardService(
            _queries.Object, _propertyRepository.Object, _organizationScopeAccessor.Object, _currentOrganizationAccessor.Object);
    }

    [Fact]
    public async Task GetSummaryAsync_NoOrganization_ThrowsValidation()
    {
        await Assert.ThrowsAsync<AppValidationException>(() => _service.GetSummaryAsync(new DashboardSummaryQuery()));
    }

    [Fact]
    public async Task GetSummaryAsync_DefaultsToHeaderOrganizationAndCurrentMonth()
    {
        _currentOrganizationAccessor.SetupGet(a => a.OrganizationId).Returns(_organizationId);

        await _service.GetSummaryAsync(new DashboardSummaryQuery());

        _queries.Verify(q => q.GetSummaryAsync(
            _organizationId, null, CurrentMonth, It.IsAny<DateOnly>(), DashboardSummaryQuery.DefaultExpiringWithinDays,
            It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task GetSummaryAsync_OrganizationOutOfScope_ThrowsNotFound()
    {
        var query = new DashboardSummaryQuery { OrganizationId = Guid.NewGuid() };

        await Assert.ThrowsAsync<AppNotFoundException>(() => _service.GetSummaryAsync(query));
        _queries.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetSummaryAsync_PropertyOfAnotherOrganization_ThrowsNotFound()
    {
        var property = TestEntities.New<Property>(new { Id = Guid.NewGuid(), OrganizationId = Guid.NewGuid(), Name = "Other" });
        _propertyRepository.Setup(r => r.GetByIdAsync(property.Id, It.IsAny<CancellationToken>())).ReturnsAsync(property);
        var query = new DashboardSummaryQuery { OrganizationId = _organizationId, PropertyId = property.Id };

        await Assert.ThrowsAsync<AppNotFoundException>(() => _service.GetSummaryAsync(query));
        _queries.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetRevenueAsync_DefaultsToTheLastSixMonths()
    {
        await _service.GetRevenueAsync(new DashboardRevenueQuery { OrganizationId = _organizationId });

        _queries.Verify(q => q.GetRevenueAsync(
            _organizationId, null, CurrentMonth.AddMonths(-5), CurrentMonth, It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task GetRevenueAsync_TwentyFourMonths_IsAllowed()
    {
        var query = new DashboardRevenueQuery
        {
            OrganizationId = _organizationId,
            From = CurrentMonth.AddMonths(-23).FirstDay,
            To = CurrentMonth.FirstDay
        };

        await _service.GetRevenueAsync(query);

        _queries.Verify(q => q.GetRevenueAsync(
            _organizationId, null, CurrentMonth.AddMonths(-23), CurrentMonth, It.IsAny<CancellationToken>()));
    }

    [Theory]
    [InlineData(-24, 0)]
    [InlineData(1, null)]
    [InlineData(0, -1)]
    public async Task GetRevenueAsync_RangeOutOfBounds_ThrowsValidation(int fromOffset, int? toOffset)
    {
        var query = new DashboardRevenueQuery
        {
            OrganizationId = _organizationId,
            From = CurrentMonth.AddMonths(fromOffset).FirstDay,
            To = toOffset is { } offset ? CurrentMonth.AddMonths(offset).FirstDay : null
        };

        await Assert.ThrowsAsync<AppValidationException>(() => _service.GetRevenueAsync(query));
        _queries.VerifyNoOtherCalls();
    }
}
