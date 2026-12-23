using BoardingHouse.Domain.Identity;

namespace BoardingHouse.Application.Services.Caching;

public interface IUserCache
{
    // Not cached if the user was invalidated while loading: a read from before a commit must not outlive it
    Task<User?> GetOrLoadAsync(Guid userId, Func<CancellationToken, Task<User?>> load, CancellationToken cancellationToken = default);

    Task InvalidateAsync(Guid userId, CancellationToken cancellationToken = default);
}
