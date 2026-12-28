using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Application.Events;

// Queries saved rows only: the token issued in the same save (the session that changed the password) survives
public class SessionRevocationHandler(IRefreshTokenRepository refreshTokenRepository)
    : IDomainEventHandler<PasswordChanged>, IDomainEventHandler<UserDeactivated>
{
    public Task HandleAsync(PasswordChanged domainEvent, CancellationToken cancellationToken) =>
        RevokeAllAsync(domainEvent.UserId, domainEvent.Reason, domainEvent.ChangedAt, cancellationToken);

    public Task HandleAsync(UserDeactivated domainEvent, CancellationToken cancellationToken) =>
        RevokeAllAsync(domainEvent.UserId, RevokedReason.AccountDeactivated, domainEvent.DeactivatedAt, cancellationToken);

    private async Task RevokeAllAsync(
        Guid userId, RevokedReason reason, DateTimeOffset revokedAt, CancellationToken cancellationToken)
    {
        foreach (var token in await refreshTokenRepository.GetActiveByUserIdAsync(userId, cancellationToken))
        {
            token.Revoke(reason, revokedAt);
        }
    }
}
