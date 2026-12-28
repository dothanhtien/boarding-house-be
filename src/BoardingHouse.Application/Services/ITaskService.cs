using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Tasks;

namespace BoardingHouse.Application.Services;

public interface ITaskService
{
    Task<PagedResult<TaskResponse>> SearchAsync(TaskListQuery query, CancellationToken cancellationToken = default);
    Task<TaskSummaryResponse> GetSummaryAsync(TaskSummaryQuery query, CancellationToken cancellationToken = default);
    Task<TaskDetailResponse> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TaskDetailResponse> CreateAsync(CreateTaskRequest request, CancellationToken cancellationToken = default);
    Task<TaskDetailResponse> UpdateAsync(Guid id, UpdateTaskRequest request, CancellationToken cancellationToken = default);
    Task<TaskDetailResponse> StartAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TaskDetailResponse> CompleteAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TaskDetailResponse> CancelAsync(Guid id, CancelTaskRequest request, CancellationToken cancellationToken = default);
}
