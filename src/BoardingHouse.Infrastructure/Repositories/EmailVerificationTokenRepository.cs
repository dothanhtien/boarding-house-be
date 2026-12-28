using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BoardingHouse.Infrastructure.Repositories;

public class EmailVerificationTokenRepository(AppDbContext context) : IEmailVerificationTokenRepository
{
    public async Task AddAsync(EmailVerificationToken token, CancellationToken cancellationToken = default) =>
        await context.EmailVerificationTokens.AddAsync(token, cancellationToken);

    public Task<EmailVerificationToken?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        context.EmailVerificationTokens.FirstOrDefaultAsync(t => t.UserId == userId, cancellationToken);

    public Task<EmailVerificationToken?> GetByUserIdForUpdateAsync(Guid userId, CancellationToken cancellationToken = default) =>
        context.EmailVerificationTokens
            .FromSql($"SELECT * FROM email_verification_tokens WHERE user_id = {userId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    public Task<EmailVerificationToken?> GetByTokenHashForUpdateAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        context.EmailVerificationTokens
            .FromSql($"SELECT * FROM email_verification_tokens WHERE token_hash = {tokenHash} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    public void Remove(EmailVerificationToken token) => context.EmailVerificationTokens.Remove(token);
}
