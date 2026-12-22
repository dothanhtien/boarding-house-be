using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Application.Events;

// A new password ends every session: its refresh tokens stop working, and access tokens issued before
// User.PasswordChangedAt are refused when validated. Only rows already in the database are revoked, so a token issued
// in the same save survives (PUT /api/auth/me/password keeps the session that changed it)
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
