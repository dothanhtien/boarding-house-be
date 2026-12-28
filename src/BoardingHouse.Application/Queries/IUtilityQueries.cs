using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.UtilityReadings;
using BoardingHouse.Application.DTOs.UtilityServices;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.Queries;

public interface IUtilityQueries
{
    Task<List<UtilityServiceResponse>> ListServicesAsync(
        UtilityServiceListQuery query, CancellationToken cancellationToken = default);

    Task<UtilityServiceResponse?> GetServiceAsync(Guid id, CancellationToken cancellationToken = default);

    Task<PagedResult<UtilityReadingRoomListItemResponse>> SearchReadingRoomsAsync(
        Guid propertyId, UtilityReadingRoomListQuery query, CancellationToken cancellationToken = default);

    Task<UtilityReadingRoomMetersResponse?> GetRoomMetersAsync(
        Guid roomId, BillingMonth? readingMonth, CancellationToken cancellationToken = default);

    Task<PagedResult<UtilityReadingResponse>> SearchReadingsByLeaseAsync(
        Guid leaseId, LeaseUtilityReadingListQuery query, CancellationToken cancellationToken = default);
}
