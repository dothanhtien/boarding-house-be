using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Leasing;

public sealed record LeaseActivated(Guid LeaseId, Guid RoomId) : IDomainEvent;

public sealed record LeaseEnded(Guid LeaseId, Guid RoomId) : IDomainEvent;
