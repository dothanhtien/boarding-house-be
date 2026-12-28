using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.Rooms;
using BoardingHouse.Application.DTOs.RoomAssets;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Mappings;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Properties;

namespace BoardingHouse.Application.Services;

public class RoomAssetService(
    IRoomRepository roomRepository,
    IRoomAssetRepository roomAssetRepository,
    IMediaCollectionService mediaCollectionService,
    IStorageProvider storageProvider,
    IUnitOfWork unitOfWork,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<RoomAssetService> logger) : IRoomAssetService
{
    public async Task<RoomDetailsAssetResponse> CreateAsync(
        Guid roomId,
        CreateRoomAssetInput input,
        CancellationToken cancellationToken = default)
    {
        var assetId = Guid.NewGuid();
        var files = input.Files;

        RoomAsset asset;
        if (files.Count == 0)
        {
            asset = await unitOfWork.ExecuteInTransactionAsync(
                ct => AddAssetAsync(roomId, assetId, input, [], ct), cancellationToken);
        }
        else
        {
            var room = await roomRepository.GetByIdWithPropertyAsync(roomId, cancellationToken)
                ?? throw new AppNotFoundException(NotFoundMessages.Room(roomId));

            var organizationId = room.Property!.OrganizationId;
            await organizationScopeAccessor.EnsureScopeAsync(
                organizationId, PermissionResources.Room, PermissionActions.Update, NotFoundMessages.Room(roomId), cancellationToken);

            asset = await mediaCollectionService.AddAsync(
                MediaAssetEntityType.RoomAssetConditionPhoto,
                files,
                RoomAssetConditionHistoryService.PhotoFolder(organizationId, roomId, assetId),
                organizationId,
                (uploaded, ct) => AddAssetAsync(roomId, assetId, input, uploaded, ct),
                cancellationToken);
        }

        logger.LogInformation("Room asset created ({RoomAssetId}), {Count} photos", assetId, files.Count);

        var history = asset.ConditionHistories.Single();
        return asset.ToDetailsResponse(
            history.Media.Count == 0 ? null : history.ToCurrentPhotosResponse(isLatest: true, storageProvider));
    }

    private async Task<RoomAsset> AddAssetAsync(
        Guid roomId,
        Guid assetId,
        CreateRoomAssetInput input,
        IReadOnlyList<MediaAsset> uploaded,
        CancellationToken cancellationToken)
    {
        var (_, organizationId) = await roomRepository.GetByIdWithOrganizationIdForShareAsync(roomId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Room(roomId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.Room, PermissionActions.Update, NotFoundMessages.Room(roomId), cancellationToken);

        var asset = RoomAsset.Create(
            assetId,
            roomId,
            input.Name,
            input.Quantity,
            input.PurchaseDate,
            input.PurchaseUnitPrice,
            input.Note,
            uploaded,
            currentUserAccessor.RequiredUser.Id,
            DateTimeOffset.UtcNow);

        await roomAssetRepository.AddAsync(asset, cancellationToken);

        return asset;
    }

    public async Task<RoomAssetResponse> UpdateAsync(Guid roomId, Guid assetId, UpdateRoomAssetRequest request, CancellationToken cancellationToken = default)
    {
        var asset = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var (existing, organizationId) = await roomAssetRepository.GetByIdWithOrganizationIdForUpdateAsync(roomId, assetId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.RoomAsset(assetId));

            await organizationScopeAccessor.EnsureScopeAsync(
                organizationId, PermissionResources.Room, PermissionActions.Update, NotFoundMessages.RoomAsset(assetId), ct);

            existing.Update(
                request.Name.OrKeep(existing.Name)!,
                request.Quantity.OrKeep(existing.Quantity),
                request.PurchaseDate.OrKeep(existing.PurchaseDate),
                request.PurchaseUnitPrice.OrKeep(existing.PurchaseUnitPrice),
                request.Note.OrKeep(existing.Note));

            return existing;
        }, cancellationToken);

        logger.LogInformation("Room asset updated ({RoomAssetId})", asset.Id);

        return asset.ToResponse();
    }

    public async Task DeleteAsync(Guid roomId, Guid assetId, CancellationToken cancellationToken = default)
    {
        var removedPhotos = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var (existing, organizationId) = await roomAssetRepository.GetAggregateForUpdateAsync(roomId, assetId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.RoomAsset(assetId));

            await organizationScopeAccessor.EnsureScopeAsync(
                organizationId, PermissionResources.Room, PermissionActions.Update, NotFoundMessages.RoomAsset(assetId), ct);

            var photos = existing.RemoveAllConditionPhotos();
            mediaCollectionService.StageRemove(photos);
            roomAssetRepository.SoftDelete(existing);

            return photos;
        }, cancellationToken);

        await mediaCollectionService.CompleteAsync(removedPhotos);

        logger.LogInformation("Room asset soft-deleted ({RoomAssetId}), {Count} condition photos removed", assetId, removedPhotos.Count);
    }

    public async Task<SplitRoomAssetResponse> SplitAsync(Guid roomId, Guid assetId, SplitRoomAssetRequest request, CancellationToken cancellationToken = default)
    {
        var (original, split) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            _ = await roomRepository.GetByIdWithOrganizationIdForShareAsync(roomId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Room(roomId));

            var (existing, organizationId) = await roomAssetRepository.GetByIdWithOrganizationIdForUpdateAsync(roomId, assetId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.RoomAsset(assetId));

            await organizationScopeAccessor.EnsureScopeAsync(
                organizationId, PermissionResources.Room, PermissionActions.Update, NotFoundMessages.RoomAsset(assetId), ct);

            var created = existing.Split(
                request.Quantity, request.NewCondition, request.Note, currentUserAccessor.RequiredUser.Id, DateTimeOffset.UtcNow);

            await roomAssetRepository.AddAsync(created, ct);

            return (existing, created);
        }, cancellationToken);

        logger.LogInformation(
            "Room asset split ({RoomAssetId} -> {SplitRoomAssetId}, quantity {Quantity})", original.Id, split.Id, request.Quantity);

        return new SplitRoomAssetResponse
        {
            Original = original.ToResponse(),
            Split = split.ToResponse()
        };
    }
}
