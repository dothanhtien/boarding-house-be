using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.Infrastructure.Repositories;

public class UserRepository(AppDbContext context) : Repository<User>(context), IUserRepository
{
    public async Task<User?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default)
    {
        // The JWT handler may already track this user (cache miss): a query returns that instance with the values read
        // before the lock, so reload it from the locked row
        var trackedBefore = Context.Users.Local.Any(u => u.Id == id);

        var user = await Context.Users
            .FromSql($"SELECT * FROM users WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (user is not null && trackedBefore)
        {
            await Context.Entry(user).ReloadAsync(cancellationToken);
        }

        return user;
    }

    public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        Context.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email.ToLower(), cancellationToken);

    public Task<User?> GetByPhoneAsync(string phone, CancellationToken cancellationToken = default) =>
        Context.Users.FirstOrDefaultAsync(u => u.Phone == phone, cancellationToken);

    public Task<bool> ExistsByEmailOrPhoneAsync(string? email, string? phone, CancellationToken cancellationToken = default) =>
        Context.Users.AnyAsync(u =>
            (email != null && u.Email != null && u.Email.ToLower() == email.ToLower())
            || (phone != null && u.Phone == phone),
            cancellationToken);

    public Task<bool> ExistsByEmailExcludingUserAsync(string email, Guid excludeUserId, CancellationToken cancellationToken = default) =>
        Context.Users.AnyAsync(u => u.Id != excludeUserId && u.Email != null && u.Email.ToLower() == email.ToLower(), cancellationToken);

    public Task<bool> ExistsByPhoneExcludingUserAsync(string phone, Guid excludeUserId, CancellationToken cancellationToken = default) =>
        Context.Users.AnyAsync(u => u.Id != excludeUserId && u.Phone == phone, cancellationToken);

    public Task<List<User>> ListByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
        Context.Users.Where(u => ids.Contains(u.Id)).ToListAsync(cancellationToken);
}
