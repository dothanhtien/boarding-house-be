using BoardingHouse.Domain.Tasks;

namespace BoardingHouse.Application.Services.Tasks;

/// <summary>
/// Reports the system tasks of one kind that are open right now in an organization, or only those whose
/// <see cref="TaskSystemDetails.RoomId"/> is the given room. Must be a pure read that filters exactly: the
/// synchronizer creates what it does not hold and resolves what is missing from the answer.
/// </summary>
public interface ITaskProvider
{
    string Kind { get; }

    Task<IReadOnlyList<TaskSystemDetails>> ListOpenAsync(
        Guid organizationId, DateOnly today, Guid? roomId = null, CancellationToken cancellationToken = default);
}
