using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class RefreshTokenRepository(AppDbContext context) : IRefreshTokenRepository
{
    public Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        context.Set<RefreshToken>().FirstOrDefaultAsync(r => r.TokenHash == tokenHash, cancellationToken);

    public Task<Guid?> GetUserIdByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        context.Set<RefreshToken>()
            .Where(r => r.TokenHash == tokenHash)
            .Select(r => (Guid?)r.UserId)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<RefreshToken?> GetByTokenHashForUpdateAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        context.Set<RefreshToken>()
            .FromSql($"SELECT * FROM refresh_tokens WHERE token_hash = {tokenHash} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> IsActiveAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.Set<RefreshToken>()
            .AnyAsync(r => r.Id == id && r.RevokedAt == null && r.ExpiresAt > DateTimeOffset.UtcNow, cancellationToken);

    public Task<List<RefreshToken>> GetActiveByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        context.Set<RefreshToken>()
            .Where(r => r.UserId == userId && r.RevokedAt == null && r.ExpiresAt > DateTimeOffset.UtcNow)
            .ToListAsync(cancellationToken);

    public async Task AddAsync(RefreshToken refreshToken, CancellationToken cancellationToken = default) =>
        await context.Set<RefreshToken>().AddAsync(refreshToken, cancellationToken);
}
