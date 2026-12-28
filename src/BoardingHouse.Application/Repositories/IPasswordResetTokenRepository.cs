using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Application.Repositories;

public interface IPasswordResetTokenRepository
{
    Task AddAsync(PasswordResetToken token, CancellationToken cancellationToken = default);
    Task<PasswordResetToken?> GetByUserIdForUpdateAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<PasswordResetToken?> GetByTokenHashForUpdateAsync(string tokenHash, CancellationToken cancellationToken = default);
    void Remove(PasswordResetToken token);
}
