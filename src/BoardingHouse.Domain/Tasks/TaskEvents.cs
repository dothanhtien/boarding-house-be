using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Tasks;

// Carries the task, not its id: a new one is not saved yet when handlers run
public sealed record TaskAssigned(TaskItem Task, Guid AssigneeId) : IDomainEvent;
