using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.RoomAssetConditionHistories;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Mappings;
using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Properties;

namespace BoardingHouse.Application.Services;

public class RoomAssetConditionHistoryService(
    IRoomAssetRepository roomAssetRepository,
    IRoomQueries roomQueries,
    IMediaCollectionService mediaCollectionService,
    IStorageProvider storageProvider,
    IUnitOfWork unitOfWork,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<RoomAssetConditionHistoryService> logger) : IRoomAssetConditionHistoryService
{
    public async Task<List<RoomAssetConditionHistoryResponse>> GetAllAsync(Guid roomId, Guid assetId, CancellationToken cancellationToken = default)
    {
        var organizationId = await roomAssetRepository.GetOrganizationIdAsync(roomId, assetId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.RoomAsset(assetId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.Room,
            PermissionActions.Read,
            NotFoundMessages.RoomAsset(assetId),
            cancellationToken);

        return await roomQueries.ListConditionHistoriesAsync(assetId, cancellationToken);
    }

    public async Task<RoomAssetConditionHistoryResponse> CreateAsync(
        Guid roomId,
        Guid assetId,
        CreateRoomAssetConditionHistoryInput input,
        CancellationToken cancellationToken = default)
    {
        var files = input.Files;
        RoomAssetConditionHistory history;
        if (files.Count == 0)
        {
            history = await unitOfWork.ExecuteInTransactionAsync(
                ct => AppendEntryAsync(roomId, assetId, input, [], ct),
                cancellationToken);

            logger.LogInformation(
                "Room asset condition recorded ({RoomAssetId}), history {RoomAssetConditionHistoryId}", assetId, history.Id);
        }
        else
        {
            var organizationId = await roomAssetRepository.GetOrganizationIdAsync(roomId, assetId, cancellationToken)
                ?? throw new AppNotFoundException(NotFoundMessages.RoomAsset(assetId));

            await organizationScopeAccessor.EnsureScopeAsync(
                organizationId,
                PermissionResources.Room,
                PermissionActions.Update,
                NotFoundMessages.RoomAsset(assetId),
                cancellationToken);

            history = await mediaCollectionService.AddAsync(
                MediaAssetEntityType.RoomAssetConditionPhoto,
                files,
                PhotoFolder(organizationId, roomId, assetId),
                organizationId,
                (uploaded, ct) => AppendEntryAsync(roomId, assetId, input, uploaded, ct),
                cancellationToken);

            logger.LogInformation(
                "Room asset condition recorded with photos ({RoomAssetId}), history {RoomAssetConditionHistoryId}, {Count} photos",
                assetId, history.Id, files.Count);
        }

        return history.ToResponse(storageProvider);
    }

    public async Task<RoomAssetConditionHistoryResponse> UpdateAsync(
        Guid roomId,
        Guid assetId,
        Guid historyId,
        UpdateRoomAssetConditionHistoryInput input,
        CancellationToken cancellationToken = default)
    {
        var (note, removeIds, files) = (input.Note, input.RemoveMediaIds, input.Files);

        (RoomAssetConditionHistory History, IReadOnlyList<MediaAsset> Removed) result;
        if (files.Count == 0)
        {
            result = await unitOfWork.ExecuteInTransactionAsync(
                ct => ApplyUpdateAsync(roomId, assetId, historyId, note, removeIds, [], ct),
                cancellationToken);
        }
        else
        {
            var (current, organizationId) = await roomAssetRepository.GetAggregateAsNoTrackingAsync(roomId, assetId, cancellationToken)
                ?? throw new AppNotFoundException(NotFoundMessages.RoomAsset(assetId));

            await organizationScopeAccessor.EnsureScopeAsync(
                organizationId,
                PermissionResources.Room,
                PermissionActions.Update,
                NotFoundMessages.RoomAsset(assetId),
                cancellationToken);

            current.EnsureCanUpdateConditionHistory(historyId, removeIds, files.Count);

            result = await mediaCollectionService.AddAsync(
                MediaAssetEntityType.RoomAssetConditionPhoto,
                files,
                PhotoFolder(organizationId, roomId, assetId),
                organizationId,
                (uploaded, ct) => ApplyUpdateAsync(roomId, assetId, historyId, note, removeIds, uploaded, ct),
                cancellationToken);
        }

        await mediaCollectionService.CompleteAsync(result.Removed);

        logger.LogInformation(
            "Room asset condition history updated ({RoomAssetConditionHistoryId}), {Removed} photos removed, {Added} added",
            historyId, result.Removed.Count, files.Count);

        return result.History.ToResponse(storageProvider);
    }

    private async Task<RoomAssetConditionHistory> AppendEntryAsync(
        Guid roomId,
        Guid assetId,
        CreateRoomAssetConditionHistoryInput input,
        IReadOnlyList<MediaAsset> uploaded,
        CancellationToken cancellationToken)
    {
        var (asset, organizationId) = await roomAssetRepository.GetByIdWithOrganizationIdForUpdateAsync(roomId, assetId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.RoomAsset(assetId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.Room,
            PermissionActions.Update,
            NotFoundMessages.RoomAsset(assetId),
            cancellationToken);

        return asset.ChangeCondition(
            input.NewCondition, input.Note, uploaded, currentUserAccessor.RequiredUser.Id, DateTimeOffset.UtcNow);
    }

    private async Task<(RoomAssetConditionHistory History, IReadOnlyList<MediaAsset> Removed)> ApplyUpdateAsync(
        Guid roomId,
        Guid assetId,
        Guid historyId,
        Optional<string?> note,
        IReadOnlyCollection<Guid> removeIds,
        IReadOnlyList<MediaAsset> uploaded,
        CancellationToken cancellationToken)
    {
        var (asset, organizationId) = await roomAssetRepository.GetAggregateForUpdateAsync(roomId, assetId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.RoomAsset(assetId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.Room,
            PermissionActions.Update,
            NotFoundMessages.RoomAsset(assetId),
            cancellationToken);

        var result = asset.UpdateConditionHistory(
            historyId, note.ToChange(), removeIds, uploaded, currentUserAccessor.RequiredUser.Id, DateTimeOffset.UtcNow);
        mediaCollectionService.StageRemove(result.RemovedPhotos);

        return result;
    }

    internal static string PhotoFolder(Guid organizationId, Guid roomId, Guid assetId) =>
        $"organizations/{organizationId}/rooms/{roomId}/assets/{assetId}";
}
