using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class PasswordResetTokenRepository(AppDbContext context) : IPasswordResetTokenRepository
{
    public async Task AddAsync(PasswordResetToken token, CancellationToken cancellationToken = default) =>
        await context.PasswordResetTokens.AddAsync(token, cancellationToken);

    public Task<PasswordResetToken?> GetByUserIdForUpdateAsync(Guid userId, CancellationToken cancellationToken = default) =>
        context.PasswordResetTokens
            .FromSql($"SELECT * FROM password_reset_tokens WHERE user_id = {userId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    public Task<PasswordResetToken?> GetByTokenHashForUpdateAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        context.PasswordResetTokens
            .FromSql($"SELECT * FROM password_reset_tokens WHERE token_hash = {tokenHash} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    public void Remove(PasswordResetToken token) => context.PasswordResetTokens.Remove(token);
}
