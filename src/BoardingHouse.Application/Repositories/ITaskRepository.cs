using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.Repositories;

public interface ITaskRepository : IRepository<TaskItem>
{
    Task<TaskItem?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken = default);

    Task<List<TaskItem>> ListOpenSystemForUpdateAsync(
        Guid organizationId, string kind, Guid? roomId = null, CancellationToken cancellationToken = default);
}
