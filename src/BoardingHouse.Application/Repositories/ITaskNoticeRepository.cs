using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.Repositories;

public interface ITaskNoticeRepository
{
    Task<List<Guid>> ListTaskIdsToNotifyAsync(DateOnly today, CancellationToken cancellationToken = default);

    Task AddAsync(TaskNotice notice, CancellationToken cancellationToken = default);
}
