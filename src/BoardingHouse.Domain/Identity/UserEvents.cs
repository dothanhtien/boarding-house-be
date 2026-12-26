using BoardingHouse.Domain.Common;

namespace BoardingHouse.Domain.Identity;

public sealed record PasswordChanged(Guid UserId, RevokedReason Reason, DateTimeOffset ChangedAt) : IDomainEvent;

public sealed record UserDeactivated(Guid UserId, DateTimeOffset DeactivatedAt) : IDomainEvent;
