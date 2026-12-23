using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Application.Events;

// Queries saved rows only: the token issued in the same save (the session that changed the password) survives
public class SessionRevocationHandler(IRefreshTokenRepository refreshTokenRepository) : IDomainEventHandler<PasswordChanged>
{
    public async Task HandleAsync(PasswordChanged domainEvent, CancellationToken cancellationToken)
    {
        foreach (var token in await refreshTokenRepository.GetActiveByUserIdAsync(domainEvent.UserId, cancellationToken))
        {
            token.Revoke(domainEvent.Reason, domainEvent.ChangedAt);
        }
    }
}
