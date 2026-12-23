using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Application.Repositories;

public interface IRefreshTokenRepository
{
    Task<List<RefreshToken>> GetActiveSuccessorsAsync(RefreshToken token, CancellationToken cancellationToken = default);

    Task<Guid?> GetUserIdByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default);

    Task<RefreshToken?> GetByTokenHashForUpdateAsync(string tokenHash, CancellationToken cancellationToken = default);

    Task<RefreshToken?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<List<RefreshToken>> GetActiveByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);

    Task AddAsync(RefreshToken refreshToken, CancellationToken cancellationToken = default);
}
