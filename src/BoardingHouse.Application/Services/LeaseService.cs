using System.Security.Cryptography;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.BackgroundJobs;
using BoardingHouse.Application.Services.Tasks;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Payments;

namespace BoardingHouse.Application.Services;

public class LeaseService(
    IUserRepository userRepository,
    IRoomRepository roomRepository,
    ILeaseRepository leaseRepository,
    ILeaseQueries leaseQueries,
    IUtilityServiceRepository utilityServiceRepository,
    IDepositReturnRepository depositReturnRepository,
    IInvoiceRepository invoiceRepository,
    IUnitOfWork unitOfWork,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentUserAccessor currentUserAccessor,
    ICurrentOrganizationAccessor currentOrganizationAccessor,
    ITaskSynchronizer taskSynchronizer,
    IBackgroundJobQueue backgroundJobQueue,
    ILogger<LeaseService> logger) : ILeaseService
{
    public async Task<PagedResult<LeaseResponse>> GetAllAsync(LeaseListQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = query.OrganizationId ?? currentOrganizationAccessor.OrganizationId;

        var scope = await organizationScopeAccessor.GetScopeAsync(
            PermissionResources.Lease,
            PermissionActions.Read,
            cancellationToken);

        if (organizationId is not null)
        {
            scope.EnsureAllows(organizationId.Value);
        }

        var allowedOrganizationIds = organizationId is null && !scope.IsUnrestricted ? scope.OrganizationIds : null;

        return await leaseQueries.SearchAsync(query, organizationId, allowedOrganizationIds, cancellationToken);
    }

    public async Task<LeaseResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var lease = await leaseQueries.GetAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

        await organizationScopeAccessor.EnsureScopeAsync(
            lease.OrganizationId,
            PermissionResources.Lease,
            PermissionActions.Read,
            NotFoundMessages.Lease(id),
            cancellationToken
        );

        return lease;
    }

    public async Task<LeaseResponse> CreateAsync(CreateLeaseRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            var lease = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var (room, organizationId) = await roomRepository.GetByIdWithOrganizationIdForShareAsync(request.RoomId, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.Room(request.RoomId));

                await organizationScopeAccessor.EnsureScopeAsync(
                    organizationId,
                    PermissionResources.Lease,
                    PermissionActions.Create,
                    NotFoundMessages.Room(request.RoomId),
                    ct);

                if (request.PreviousLeaseId is { } previousLeaseId)
                {
                    await EnsureCanBePreviousLeaseAsync(previousLeaseId, organizationId, room.Id, leaseId: null, ct);
                }

                var tenants = request.Tenants ?? [];
                var users = await GetUsersAsync(tenants.Select(t => t.UserId).ToList(), ct);
                var utilityServices = await GetUtilityServiceSelectionsAsync(request.UtilityServices ?? [], ct);
                var currentUserId = currentUserAccessor.RequiredUser.Id;

                var created = Lease.CreateDraft(
                    organizationId,
                    room,
                    request.PreviousLeaseId,
                    request.LeaseCode ?? GenerateLeaseCode(),
                    request.StartDate,
                    request.EndDate,
                    request.MonthlyRent,
                    request.DepositAmount,
                    tenants.Select(t => new TenantChange
                    {
                        UserId = t.UserId,
                        IsRepresentative = t.IsRepresentative,
                        JoinedDate = t.JoinedDate
                    }).ToList(),
                    users,
                    utilityServices,
                    DateTimeOffset.UtcNow,
                    currentUserId);

                await leaseRepository.AddAsync(created, ct);

                return created;
            }, cancellationToken);

            logger.LogInformation("Lease created ({LeaseId})", lease.Id);
            await taskSynchronizer.TrySyncRoomAsync(lease.OrganizationId, lease.RoomId);
            return await GetDetailAsync(lease.Id, cancellationToken);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueIndexNames.LeaseOrganizationIdLeaseCode)
        {
            logger.LogWarning("Create lease failed: lease code already in use in organization (room {RoomId})", request.RoomId);
            throw new AppConflictException(request.LeaseCode is null
                ? "The generated lease code collided with an existing one, please retry"
                : "A lease with this code already exists in the organization");
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueIndexNames.LeasePreviousLeaseId)
        {
            logger.LogWarning("Create lease failed: previous lease already renewed ({PreviousLeaseId})", request.PreviousLeaseId);
            throw new AppConflictException(Lease.AlreadyRenewedMessage);
        }
    }

    public async Task<LeaseResponse> UpdateAsync(Guid id, UpdateLeaseRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            var lease = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var roomId = await leaseRepository.GetRoomIdAsync(id, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

                var (room, _) = await roomRepository.GetByIdWithOrganizationIdForShareAsync(roomId, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

                var existing = await leaseRepository.GetAggregateForUpdateAsync(id, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

                await organizationScopeAccessor.EnsureScopeAsync(
                    existing.OrganizationId,
                    PermissionResources.Lease,
                    PermissionActions.Update,
                    NotFoundMessages.Lease(id),
                    ct);

                if (existing.RoomId != roomId)
                {
                    throw new AppConflictException("The lease was modified concurrently, please retry");
                }

                var current = existing.CurrentTerms;
                var terms = new LeaseTerms(
                    request.PreviousLeaseId.OrKeep(current.PreviousLeaseId),
                    request.LeaseCode.OrKeep(current.LeaseCode)!,
                    request.StartDate.OrKeep(current.StartDate),
                    request.EndDate.OrKeep(current.EndDate),
                    request.MonthlyRent.OrKeep(current.MonthlyRent),
                    request.DepositAmount.OrKeep(current.DepositAmount));

                var tenantChanges = request.Tenants.IsSet ? request.Tenants.Value!.Select(ToTenantChange).ToList() : null;
                var newUserIds = tenantChanges?.Where(c => c.TenantId is null).Select(c => c.UserId!.Value) ?? [];

                // A tenant who moved out can be deleted (UserService.DeleteAsync): lock the user before making the stay current again,
                // or a deletion running at the same time would leave a deleted user as a current tenant
                var reopenedUserIds = existing.GetUserIdsOfReopenedStays(tenantChanges ?? [], Today);
                var users = await GetUsersAsync(newUserIds.Union(reopenedUserIds).ToList(), ct);

                existing.Update(terms, tenantChanges, users, room, Today, currentUserAccessor.RequiredUser.Id);

                if (request.PreviousLeaseId is { IsSet: true, Value: { } previousLeaseId })
                {
                    await EnsureCanBePreviousLeaseAsync(previousLeaseId, existing.OrganizationId, existing.RoomId, existing.Id, ct);

                    if (await leaseRepository.IsInRenewalChainAsync(existing.Id, previousLeaseId, ct))
                    {
                        throw new AppValidationException("PreviousLeaseId would create a cycle in the renewal chain");
                    }
                }

                if (existing.HasPendingTenantChanges)
                {
                    await unitOfWork.SaveChangesAsync(ct);
                    existing.ApplyPendingTenantChanges();
                }

                return existing;
            }, cancellationToken);

            logger.LogInformation("Lease updated ({LeaseId})", lease.Id);
            await taskSynchronizer.TrySyncRoomAsync(lease.OrganizationId, lease.RoomId);
            return await GetDetailAsync(lease.Id, cancellationToken);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueIndexNames.LeaseOrganizationIdLeaseCode)
        {
            logger.LogWarning("Update lease failed: lease code already in use in organization ({LeaseId})", id);
            throw new AppConflictException("A lease with this code already exists in the organization");
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueIndexNames.LeasePreviousLeaseId)
        {
            logger.LogWarning("Update lease failed: previous lease already renewed ({LeaseId})", id);
            throw new AppConflictException(Lease.AlreadyRenewedMessage);
        }
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var (organizationId, roomId) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var lease = await leaseRepository.GetByIdWithTenantsForDeleteAsync(id, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

            await organizationScopeAccessor.EnsureScopeAsync(
                lease.OrganizationId,
                PermissionResources.Lease,
                PermissionActions.Delete,
                NotFoundMessages.Lease(id),
                ct);

            lease.EnsureCanBeDeleted(await leaseRepository.ExistsByPreviousLeaseIdAsync(id, cancellationToken: ct));
            leaseRepository.SoftDelete(lease);

            return (lease.OrganizationId, lease.RoomId);
        }, cancellationToken);

        logger.LogInformation("Lease soft-deleted ({LeaseId})", id);
        await taskSynchronizer.TrySyncRoomAsync(organizationId, roomId);
    }

    public async Task<LeaseResponse> ActivateAsync(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var lease = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var roomId = await leaseRepository.GetRoomIdAsync(id, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

                var (room, _) = await roomRepository.GetByIdWithOrganizationIdForUpdateAsync(roomId, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

                var existing = await leaseRepository.GetAggregateForUpdateAsync(id, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

                await organizationScopeAccessor.EnsureScopeAsync(
                    existing.OrganizationId,
                    PermissionResources.Lease,
                    PermissionActions.Activate,
                    NotFoundMessages.Lease(id),
                    ct);

                if (existing.RoomId != room.Id)
                {
                    throw new AppConflictException("The lease was modified concurrently, please retry");
                }

                if (existing.CanTransitionTo(LeaseStatus.Active))
                {
                    if (await leaseRepository.ExistsActiveByRoomIdAsync(room.Id, ct))
                    {
                        throw new AppConflictException("Room already has an active lease");
                    }

                    var chainIds = await leaseRepository.ListRenewalChainIdsAsync(existing.Id, ct);
                    // One month back: a closed lease is paid until the end of its last period, which may reach this start date
                    existing.EnsureStartsAfterStaysOf(
                        await leaseRepository.ListClosedByRoomIdSinceAsync(room.Id, existing.StartDate.AddMonths(-1), ct),
                        chainIds);
                    existing.EnsureStartsAfterBilledRent(
                        await invoiceRepository.ListBilledRentsAsync(chainIds, existing.StartDate, ct));
                }

                var tenantUsers = await userRepository.ListByIdsAsync(existing.Tenants.Select(t => t.UserId).ToList(), ct);
                existing.Activate(
                    room, tenantUsers.ToDictionary(u => u.Id), DateTimeOffset.UtcNow, Today, currentUserAccessor.RequiredUser.Id);

                return existing;
            }, cancellationToken);

            logger.LogInformation("Lease activated ({LeaseId})", lease.Id);
            QueueFirstInvoice(lease);
            await taskSynchronizer.TrySyncRoomAsync(lease.OrganizationId, lease.RoomId);
            return await GetDetailAsync(lease.Id, cancellationToken);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueIndexNames.LeaseRoomIdActive)
        {
            logger.LogWarning("Activate lease failed: room already has an active lease ({LeaseId})", id);
            throw new AppConflictException("Room already has an active lease");
        }
    }

    // Only logged: the lease is active, and the daily job creates the invoice anyway
    private void QueueFirstInvoice(Lease lease)
    {
        try
        {
            backgroundJobQueue.Enqueue<GenerateDueInvoicesJob>(
                job => job.RunForLeaseAsync(lease.OrganizationId, lease.Id, CancellationToken.None));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "First invoice of lease {LeaseId} not queued", lease.Id);
        }
    }

    public async Task<LeaseResponse> TerminateAsync(Guid id, TerminateLeaseRequest request, CancellationToken cancellationToken = default)
    {
        var lease = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var roomId = await leaseRepository.GetRoomIdAsync(id, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

            var (room, _) = await roomRepository.GetByIdWithOrganizationIdForUpdateAsync(roomId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

            var existing = await leaseRepository.GetAggregateForUpdateAsync(id, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

            await organizationScopeAccessor.EnsureScopeAsync(
                existing.OrganizationId,
                PermissionResources.Lease,
                PermissionActions.Terminate,
                NotFoundMessages.Lease(id),
                ct);

            if (existing.RoomId != room.Id)
            {
                throw new AppConflictException("The lease was modified concurrently, please retry");
            }

            existing.Terminate(
                DateTimeOffset.UtcNow, Today, currentUserAccessor.RequiredUser.Id, request.LeftDate, request.Reason);

            return existing;
        }, cancellationToken);

        logger.LogInformation("Lease terminated ({LeaseId})", lease.Id);
        await taskSynchronizer.TrySyncRoomAsync(lease.OrganizationId, lease.RoomId);
        return await GetDetailAsync(lease.Id, cancellationToken);
    }

    public async Task<List<LeaseStatusHistoryResponse>> GetStatusHistoriesAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var organizationId = await leaseRepository.GetOrganizationIdAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId,
            PermissionResources.Lease,
            PermissionActions.Read,
            NotFoundMessages.Lease(id),
            cancellationToken);

        return await leaseQueries.ListStatusHistoriesAsync(id, cancellationToken);
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static TenantChange ToTenantChange(UpdateLeaseTenantRequest request) => new()
    {
        TenantId = request.Id,
        UserId = request.UserId,
        IsRepresentative = request.IsRepresentative,
        JoinedDate = request.JoinedDate.ToChange(),
        LeftDate = request.LeftDate.ToChange(),
        IsDeleted = request.IsDeleted
    };

    private async Task<Dictionary<Guid, User>> GetUsersAsync(List<Guid> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return [];
        }

        var users = await userRepository.ListByIdsForShareAsync(userIds, cancellationToken);
        var foundIds = users.Select(u => u.Id).ToHashSet();
        var missing = userIds.FirstOrDefault(id => !foundIds.Contains(id));
        if (missing != Guid.Empty)
        {
            throw new AppNotFoundException(NotFoundMessages.User(missing));
        }

        return users.ToDictionary(u => u.Id);
    }

    private async Task<List<LeaseUtilityServiceSelection>> GetUtilityServiceSelectionsAsync(
        List<CreateLeaseUtilityServiceRequest> requested, CancellationToken cancellationToken)
    {
        if (requested.Count == 0)
        {
            return [];
        }

        var services = (await utilityServiceRepository.ListByIdsForShareAsync(
                requested.Select(s => s.ServiceId).ToList(), cancellationToken))
            .ToDictionary(s => s.Id);

        return requested
            .Select(item => services.TryGetValue(item.ServiceId, out var service)
                ? new LeaseUtilityServiceSelection(service, item.UnitPriceOverride, item.Quantity)
                : throw new AppValidationException(
                    $"Utility service '{item.ServiceId}' must belong to the property of the lease's room"))
            .ToList();
    }

    private async Task EnsureCanBePreviousLeaseAsync(
        Guid previousLeaseId, Guid organizationId, Guid roomId, Guid? leaseId, CancellationToken cancellationToken)
    {
        var previous = await leaseRepository.GetByIdForShareAsync(previousLeaseId, cancellationToken);
        if (previous is null || previous.OrganizationId != organizationId)
        {
            throw new AppNotFoundException(NotFoundMessages.Lease(previousLeaseId));
        }

        previous.EnsureCanBeRenewedFor(
            roomId, await leaseRepository.ExistsByPreviousLeaseIdAsync(previousLeaseId, leaseId, cancellationToken));

        if (await depositReturnRepository.ExistsLiveByLeaseIdAsync(previousLeaseId, cancellationToken))
        {
            throw new AppConflictException(DepositReturn.RenewedAfterReturnMessage);
        }
    }

    private async Task<LeaseResponse> GetDetailAsync(Guid id, CancellationToken cancellationToken) =>
        await leaseQueries.GetAsync(id, cancellationToken) ?? throw new AppNotFoundException(NotFoundMessages.Lease(id));

    private static string GenerateLeaseCode() =>
        $"HD-{DateTime.UtcNow:yyMMddHHmmss}{RandomNumberGenerator.GetInt32(1_000_000):D6}";
}
