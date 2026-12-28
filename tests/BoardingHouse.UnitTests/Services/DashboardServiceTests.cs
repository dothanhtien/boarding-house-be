using Moq;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.DTOs.Dashboard;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Domain.Common;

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
