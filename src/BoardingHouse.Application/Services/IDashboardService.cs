using BoardingHouse.Application.DTOs.Dashboard;

namespace BoardingHouse.Application.Services;

public interface IDashboardService
{
    Task<DashboardSummaryResponse> GetSummaryAsync(DashboardSummaryQuery query, CancellationToken cancellationToken = default);
}
