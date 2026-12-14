using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.Services.Tasks;

/// <summary>
/// Reports the system tasks of one kind that are open right now in an organization. Must be a pure read: the
/// synchronizer creates, refreshes and resolves the tasks from what it returns.
/// </summary>
public interface ITaskProvider
{
    string Kind { get; }

    Task<IReadOnlyList<TaskSystemDetails>> ListOpenAsync(
        Guid organizationId, DateOnly today, CancellationToken cancellationToken = default);
}
