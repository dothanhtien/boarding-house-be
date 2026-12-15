using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.UtilityReadings;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Invoicing;
using BoardingHouse.Domain.Tasks;
using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Application.Services;

public class UtilityReadingService(
    IPropertyRepository propertyRepository,
    IUtilityServiceRepository utilityServiceRepository,
    IRoomRepository roomRepository,
    ILeaseRepository leaseRepository,
    IUtilityReadingRepository utilityReadingRepository,
    IInvoiceRepository invoiceRepository,
    IUtilityQueries utilityQueries,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ITaskSynchronizer taskSynchronizer,
    ILogger<UtilityReadingService> logger) : IUtilityReadingService
{
    public async Task<PagedResult<UtilityReadingRoomListItemResponse>> GetRoomsAsync(
        Guid propertyId, UtilityReadingRoomListQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = await propertyRepository.GetOrganizationIdAsync(propertyId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Property(propertyId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.UtilityReading,
            PermissionActions.Read,
            NotFoundMessages.Property(propertyId),
            cancellationToken);

        return await utilityQueries.SearchReadingRoomsAsync(propertyId, query, cancellationToken);
    }

    public async Task<UtilityReadingRoomMetersResponse> GetRoomMetersAsync(
        Guid roomId, UtilityReadingRoomMetersQuery query, CancellationToken cancellationToken = default)
    {
        var (_, organizationId) = await roomRepository.GetByIdWithOrganizationIdAsync(roomId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Room(roomId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.UtilityReading,
            PermissionActions.Read,
            NotFoundMessages.Room(roomId),
            cancellationToken);

        var readingMonth = query.ReadingMonth is { } month ? BillingMonth.FromFirstDay(month) : (BillingMonth?)null;

        return await GetRoomMetersAsync(roomId, readingMonth, cancellationToken);
    }

    public async Task<PagedResult<UtilityReadingResponse>> GetByLeaseAsync(
        Guid leaseId, LeaseUtilityReadingListQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = await leaseRepository.GetOrganizationIdAsync(leaseId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Lease(leaseId));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.UtilityReading,
            PermissionActions.Read,
            NotFoundMessages.Lease(leaseId),
            cancellationToken);

        return await utilityQueries.SearchReadingsByLeaseAsync(leaseId, query, cancellationToken);
    }

    public async Task<UtilityReadingRoomMetersResponse> RecordAsync(
        Guid roomId, RecordRoomUtilityReadingsRequest request, CancellationToken cancellationToken = default)
    {
        var readOn = request.ReadOn ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var readingMonth = BillingMonth.FromFirstDay(request.ReadingMonth!.Value);
        Guid organizationId;

        try
        {
            organizationId = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                // FOR UPDATE serializes every write on this room's meters (other record requests, reading deletes) and
                // lease status transitions of the room (they lock the room first), so the chain checks below stay true
                var (lockedRoom, roomOrganizationId) = await roomRepository.GetByIdWithOrganizationIdForUpdateAsync(roomId, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.Room(roomId));

                await organizationScopeAccessor.EnsureScopeAsync(
                    roomOrganizationId,
                    PermissionResources.UtilityReading,
                    PermissionActions.Create,
                    NotFoundMessages.Room(roomId),
                    ct);

                var meteredServices = await utilityServiceRepository.ListMeteredServicesByPropertyIdAsync(lockedRoom.PropertyId, ct);
                var serviceIds = meteredServices.Select(s => s.Id).ToHashSet();

                var latestByService = (await utilityReadingRepository.ListLatestByRoomIdAsync(lockedRoom.Id, ct))
                    .ToDictionary(r => r.ServiceId);

                var activeLease = await leaseRepository.GetActiveOfMonthByRoomIdAsync(lockedRoom.Id, readingMonth, ct);

                var errors = new Dictionary<string, string[]>();
                var readings = new List<UtilityReading>();
                var now = DateTimeOffset.UtcNow;
                var createdBy = currentUserAccessor.RequiredUser.Id;

                foreach (var (item, index) in request.Items.Select((item, index) => (item, index)))
                {
                    var itemKey = $"items[{index}]";

                    if (!serviceIds.Contains(item.ServiceId))
                    {
                        errors[itemKey] = ["The room has no metered utility service with this id"];
                        continue;
                    }

                    try
                    {
                        var latest = latestByService.GetValueOrDefault(item.ServiceId);
                        readings.Add(UtilityReading.Record(
                            lockedRoom.Id,
                            item.ServiceId,
                            UtilityReadingType.Periodic,
                            readOn,
                            readingMonth,
                            latest,
                            latest?.ReadingMonth,
                            BilledLeaseResolution.Billed(activeLease?.Id),
                            item.PreviousValue,
                            item.CurrentValue,
                            now,
                            createdBy));
                    }
                    catch (DomainException ex)
                    {
                        errors[ex.Field is null ? itemKey : $"{itemKey}.{ex.Field}"] = [ex.Message];
                    }
                }

                if (errors.Count > 0)
                {
                    throw new AppValidationException("One or more readings are invalid", errors);
                }

                await utilityReadingRepository.AddRangeAsync(readings, ct);

                return roomOrganizationId;
            }, cancellationToken);
        }
        catch (UniqueConstraintViolationException ex)
            when (ex.ConstraintName == UniqueIndexNames.UtilityReadingRoomIdReadingMonthServiceId)
        {
            logger.LogWarning(
                "Record utility readings failed: readings recorded concurrently (room {RoomId}, month {ReadingMonth})",
                roomId, readingMonth);
            throw new AppConflictException("Readings for this month were recorded by another request, please reload");
        }

        logger.LogInformation(
            "Utility readings recorded (room {RoomId}, month {ReadingMonth}, {Count} readings)",
            roomId, readingMonth, request.Items.Count);

        await taskSynchronizer.TrySyncAsync(organizationId, TaskKinds.MissingUtilityReading);

        return await GetRoomMetersAsync(roomId, readingMonth, cancellationToken);
    }

    public async Task DeleteAsync(Guid roomId, Guid readingId, CancellationToken cancellationToken = default)
    {
        var organizationId = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var (_, roomOrganizationId) = await roomRepository.GetByIdWithOrganizationIdForUpdateAsync(roomId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Room(roomId));

            await organizationScopeAccessor.EnsureScopeAsync(
                roomOrganizationId,
                PermissionResources.UtilityReading,
                PermissionActions.Delete,
                NotFoundMessages.Room(roomId),
                ct);

            var reading = await utilityReadingRepository.GetByIdAsync(roomId, readingId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.UtilityReading(readingId));

            if (await utilityReadingRepository.GetLatestIdOfMeterAsync(roomId, reading.ServiceId, ct) != reading.Id)
            {
                throw new AppConflictException("Only the latest reading of a meter can be deleted");
            }

            var invoiceNumber = await invoiceRepository.FindLiveInvoiceNumberBySourceAsync(
                InvoiceItemSourceType.Utility, reading.Id, ct);
            if (invoiceNumber is not null)
            {
                throw new AppConflictException(
                    $"The reading is billed on invoice {invoiceNumber} — cancel that invoice before deleting the reading");
            }

            utilityReadingRepository.SoftDelete(reading);

            return roomOrganizationId;
        }, cancellationToken);

        logger.LogInformation("Utility reading deleted (room {RoomId}, reading {UtilityReadingId})", roomId, readingId);

        await taskSynchronizer.TrySyncAsync(organizationId, TaskKinds.MissingUtilityReading);
    }

    private async Task<UtilityReadingRoomMetersResponse> GetRoomMetersAsync(
        Guid roomId, BillingMonth? readingMonth, CancellationToken cancellationToken) =>
        await utilityQueries.GetRoomMetersAsync(roomId, readingMonth, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Room(roomId));
}
