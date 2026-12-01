using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.DTOs.Dashboard;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.Services;

public class DashboardService(
    IDashboardQueries dashboardQueries,
    IPropertyRepository propertyRepository,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentOrganizationAccessor currentOrganizationAccessor) : IDashboardService
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<DashboardSummaryResponse> GetSummaryAsync(
        DashboardSummaryQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = await ResolveOrganizationAsync(query.OrganizationId, query.PropertyId, cancellationToken);
        var today = Today;
        var month = query.Month is { } firstDay ? BillingMonth.FromFirstDay(firstDay) : BillingMonth.Of(today);

        return await dashboardQueries.GetSummaryAsync(
            organizationId, query.PropertyId, month, today, query.ExpiringWithinDays, cancellationToken);
    }

    public async Task<List<DashboardMonthlyRevenueResponse>> GetRevenueAsync(
        DashboardRevenueQuery query, CancellationToken cancellationToken = default)
    {
        var to = query.To is { } toDay ? BillingMonth.FromFirstDay(toDay) : BillingMonth.Of(Today);
        var from = query.From is { } fromDay
            ? BillingMonth.FromFirstDay(fromDay)
            : to.AddMonths(-(DashboardRevenueQuery.DefaultMonths - 1));

        if (from > to || from.MonthsUntil(to) >= DashboardRevenueQuery.MaxMonths)
        {
            throw new AppValidationException(
                $"The range must run forward and cover at most {DashboardRevenueQuery.MaxMonths} months");
        }

        var organizationId = await ResolveOrganizationAsync(query.OrganizationId, query.PropertyId, cancellationToken);

        return await dashboardQueries.GetRevenueAsync(organizationId, query.PropertyId, from, to, cancellationToken);
    }

    private async Task<Guid> ResolveOrganizationAsync(
        Guid? requestedOrganizationId, Guid? propertyId, CancellationToken cancellationToken)
    {
        var organizationId = requestedOrganizationId ?? currentOrganizationAccessor.OrganizationId
            ?? throw new AppValidationException("OrganizationId is required — pass it explicitly or set the X-Organization-Id header");

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.Dashboard, PermissionActions.Read, cancellationToken: cancellationToken);

        if (propertyId is { } id)
        {
            var property = await propertyRepository.GetByIdAsync(id, cancellationToken);
            if (property is null || property.OrganizationId != organizationId)
            {
                throw new AppNotFoundException(NotFoundMessages.Property(id));
            }
        }

        return organizationId;
    }
}
