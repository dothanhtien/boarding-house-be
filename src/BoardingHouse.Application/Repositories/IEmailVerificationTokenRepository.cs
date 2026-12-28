using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Application.Repositories;

public interface IEmailVerificationTokenRepository
{
    Task AddAsync(EmailVerificationToken token, CancellationToken cancellationToken = default);
    Task<EmailVerificationToken?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<EmailVerificationToken?> GetByUserIdForUpdateAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<EmailVerificationToken?> GetByTokenHashForUpdateAsync(string tokenHash, CancellationToken cancellationToken = default);
    void Remove(EmailVerificationToken token);
}
