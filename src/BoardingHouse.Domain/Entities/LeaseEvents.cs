using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Entities;

public sealed record LeaseActivated(Guid LeaseId, Guid RoomId) : IDomainEvent;

public sealed record LeaseEnded(Guid LeaseId, Guid RoomId) : IDomainEvent;
