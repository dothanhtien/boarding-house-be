using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Tasks;

namespace BoardingHouse.Application.Queries;

public interface ITaskQueries
{
    Task<PagedResult<TaskResponse>> SearchAsync(
        Guid organizationId,
        IReadOnlyCollection<string> kinds,
        TaskListQuery query,
        Guid currentUserId,
        DateOnly today,
        CancellationToken cancellationToken = default);

    Task<TaskSummaryResponse> GetSummaryAsync(
        Guid organizationId,
        IReadOnlyCollection<string> kinds,
        Guid? propertyId,
        Guid currentUserId,
        DateOnly today,
        CancellationToken cancellationToken = default);

    Task<TaskDetailResponse?> GetAsync(Guid id, DateOnly today, CancellationToken cancellationToken = default);
}
