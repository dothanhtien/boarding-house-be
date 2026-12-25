using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Application.Repositories;

public interface IUserRepository : IRepository<User>
{
    Task<User?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default);

    Task<User?> GetByIdForShareAsync(Guid id, CancellationToken cancellationToken = default);

    Task<List<User>> ListByIdsForShareAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);

    Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);

    Task<User?> GetByPhoneAsync(string phone, CancellationToken cancellationToken = default);

    Task<bool> ExistsByEmailOrPhoneAsync(string? email, string? phone, CancellationToken cancellationToken = default);

    Task<bool> ExistsByEmailExcludingUserAsync(string email, Guid excludeUserId, CancellationToken cancellationToken = default);

    Task<bool> ExistsByPhoneExcludingUserAsync(string phone, Guid excludeUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Self-registered, email never verified, not created or edited since <paramref name="untouchedBefore"/>, and
    /// unused.
    /// </summary>
    Task<List<Guid>> ListReleasableUnverifiedIdsAsync(DateTimeOffset untouchedBefore, CancellationToken cancellationToken = default);

    Task<bool> IsReleasableUnverifiedAsync(Guid id, DateTimeOffset untouchedBefore, CancellationToken cancellationToken = default);

    Task<List<User>> ListByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);
}
