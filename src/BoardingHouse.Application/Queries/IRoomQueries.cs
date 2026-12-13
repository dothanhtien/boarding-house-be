using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.RoomAssetConditionHistories;
using BoardingHouse.Application.DTOs.Rooms;

namespace BoardingHouse.Application.Queries;

public interface IRoomQueries
{
    Task<PagedResult<RoomResponse>> SearchAsync(
        RoomListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default);

    Task<RoomDetailsResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<List<RoomAssetConditionHistoryResponse>> ListConditionHistoriesAsync(
        Guid assetId, CancellationToken cancellationToken = default);
}
