using BoardingHouse.Application.Common;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Application.Repositories;

public interface IUtilityReadingRepository
{
    Task<UtilityReading?> GetByIdAsync(Guid roomId, Guid readingId, CancellationToken cancellationToken = default);
    Task<bool> ExistsByServiceIdAsync(Guid serviceId, CancellationToken cancellationToken = default);
    Task<Guid> GetLatestIdOfMeterAsync(Guid roomId, Guid serviceId, CancellationToken cancellationToken = default);
    Task<List<UtilityReading>> ListLatestByRoomIdAsync(Guid roomId, CancellationToken cancellationToken = default);
    Task<Dictionary<Guid, BillingMonth>> ListLatestPeriodicMonthsAsync(Guid roomId, CancellationToken cancellationToken = default);
    Task<HashSet<(Guid ServiceId, Guid LeaseId)>> ListMoveOutsAsync(Guid roomId, CancellationToken cancellationToken = default);
    Task<List<EntityWithMedia<UtilityReading>>> ListByRoomAndMonthWithImageAsync(
        Guid roomId, BillingMonth readingMonth, CancellationToken cancellationToken = default);
    Task<List<UtilityReading>> ListUninvoicedByBilledLeaseIdAsync(
        Guid leaseId, BillingMonth upToMonth, CancellationToken cancellationToken = default);
    Task AddRangeAsync(IEnumerable<UtilityReading> readings, CancellationToken cancellationToken = default);
    void SoftDelete(UtilityReading reading);
}
