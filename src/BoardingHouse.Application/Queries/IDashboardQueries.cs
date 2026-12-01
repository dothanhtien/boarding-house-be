using BoardingHouse.Application.DTOs.Dashboard;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.Queries;

public interface IDashboardQueries
{
    Task<DashboardSummaryResponse> GetSummaryAsync(
        Guid organizationId,
        Guid? propertyId,
        BillingMonth month,
        DateOnly today,
        int expiringWithinDays,
        CancellationToken cancellationToken = default);

    Task<List<DashboardMonthlyRevenueResponse>> GetRevenueAsync(
        Guid organizationId,
        Guid? propertyId,
        BillingMonth from,
        BillingMonth to,
        CancellationToken cancellationToken = default);
}
