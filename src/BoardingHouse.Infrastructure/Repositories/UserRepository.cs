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

    public Task<User?> GetByIdForShareAsync(Guid id, CancellationToken cancellationToken = default) =>
        Context.Users
            .FromSql($"SELECT * FROM users WHERE id = {id} FOR SHARE")
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<User>> ListByIdsForShareAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
        Context.Users
            .FromSql($"SELECT * FROM users WHERE id = ANY({ids.ToArray()}) FOR SHARE")
            .ToListAsync(cancellationToken);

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

    public Task<List<Guid>> ListReleasableUnverifiedIdsAsync(DateTimeOffset untouchedBefore, CancellationToken cancellationToken = default) =>
        ReleasableUnverified(untouchedBefore).OrderBy(u => u.CreatedAt).Select(u => u.Id).ToListAsync(cancellationToken);

    public Task<bool> IsReleasableUnverifiedAsync(Guid id, DateTimeOffset untouchedBefore, CancellationToken cancellationToken = default) =>
        ReleasableUnverified(untouchedBefore).AnyAsync(u => u.Id == id, cancellationToken);

    public Task<List<User>> ListByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
        Context.Users.Where(u => ids.Contains(u.Id)).ToListAsync(cancellationToken);

    public Task<List<Guid>> GetActiveRoleIdsByUserIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Context.UserRoles
            .Where(ur => ur.UserId == userId && ur.Role!.IsActive)
            .Select(ur => ur.RoleId)
            .Distinct()
            .ToListAsync(cancellationToken);

    // Soft-deleted leases, memberships and profiles count too: the account was used. Counted from the last edit: an
    // admin who fixed the email has just mailed a new link
    private IQueryable<User> ReleasableUnverified(DateTimeOffset untouchedBefore) =>
        Context.Users.Where(u =>
            u.EmailVerificationRequired
            && u.EmailVerifiedAt == null
            && u.LastLoginAt == null
            && (u.UpdatedAt ?? u.CreatedAt) < untouchedBefore
            && !Context.LeaseTenants.IgnoreQueryFilters().Any(t => t.UserId == u.Id)
            && !Context.OrganizationMembers.IgnoreQueryFilters().Any(m => m.UserId == u.Id)
            && !Context.TenantProfiles.IgnoreQueryFilters().Any(p => p.UserId == u.Id)
            && !Context.UserRoles.IgnoreQueryFilters().Any(r => r.UserId == u.Id));
}
