using BoardingHouse.Domain.Leasing;

namespace BoardingHouse.Application.Repositories;

public interface ILeaseExpiryNoticeRepository
{
    Task<List<Guid>> ListLeaseIdsToNotifyAsync(DateOnly today, CancellationToken cancellationToken = default);

    Task AddAsync(LeaseExpiryNotice notice, CancellationToken cancellationToken = default);
}
