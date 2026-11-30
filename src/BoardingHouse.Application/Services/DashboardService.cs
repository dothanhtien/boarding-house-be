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
