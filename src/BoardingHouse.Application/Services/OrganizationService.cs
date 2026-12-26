using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Mappings;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Organizations;

namespace BoardingHouse.Application.Services;

public class OrganizationService(
    IOrganizationRepository organizationRepository,
    IPropertyRepository propertyRepository,
    IDepositReturnRepository depositReturnRepository,
    IUserRepository userRepository,
    IRoleRepository roleRepository,
    IOrganizationQueries organizationQueries,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    IOrganizationScopeAccessor organizationScopeAccessor,
    IOrganizationMembershipCache organizationMembershipCache,
    ILogger<OrganizationService> logger) : IOrganizationService
{
    public Task<PagedResult<OrganizationResponse>> GetAllAsync(OrganizationListQuery query, CancellationToken cancellationToken = default) =>
        organizationQueries.SearchAsync(query, cancellationToken);

    public async Task<OrganizationResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await organizationScopeAccessor.EnsureScopeAsync(id, PermissionResources.Organization, PermissionActions.Read, cancellationToken: cancellationToken);

        return await organizationQueries.GetAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Organization(id));
    }

    public async Task<OrganizationResponse> CreateAsync(CreateOrganizationRequest request, CancellationToken cancellationToken = default)
    {
        var (organization, owner, ownerRole) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var owner = await userRepository.GetByIdForShareAsync(request.OwnerId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.User(request.OwnerId));

            var ownerRole = await GetOrganizationRoleAsync(RoleSlugs.OrganizationAdmin, ct);

            var organization = Organization.Create(
                new OrganizationDetails(
                    request.Name,
                    request.TaxCode,
                    PhoneNumber.CreateOptional(request.Phone),
                    EmailAddress.CreateOptional(request.Email),
                    request.Province,
                    request.District,
                    request.Ward,
                    request.Address,
                    IsActive: true),
                request.OwnerId,
                ownerRole,
                currentUserAccessor.RequiredUser.Id);

            await organizationRepository.AddAsync(organization, ct);
            return (organization, owner, ownerRole);
        }, cancellationToken);

        await organizationMembershipCache.InvalidateAsync(request.OwnerId, CancellationToken.None);

        logger.LogInformation("Organization created ({OrganizationId}) with owner ({OwnerId})", organization.Id, request.OwnerId);

        return organization.ToResponse() with
        {
            Members = [organization.Members.Single().ToResponse(owner, ownerRole)]
        };
    }

    public async Task<OrganizationResponse> UpdateAsync(Guid id, UpdateOrganizationRequest request, CancellationToken cancellationToken = default)
    {
        var scope = await organizationScopeAccessor.EnsureScopeAsync(id, PermissionResources.Organization, PermissionActions.Update, cancellationToken: cancellationToken);

        var affectedMemberUserIds = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // FOR UPDATE + every member: two concurrent ownership transfers cannot both see the old owner
            var organization = await organizationRepository.GetAggregateForUpdateAsync(id, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Organization(id));

            var current = organization.Details;
            var isActive = request.IsActive.OrKeep(current.IsActive);
            var activeChanged = isActive != current.IsActive;

            // Deactivating cuts off every member, the owner included: only the platform could undo it
            if (activeChanged && !scope.IsUnrestricted)
            {
                throw new AppForbiddenException("Only a platform administrator can activate or deactivate an organization");
            }

            organization.Update(new OrganizationDetails(
                request.Name.OrKeep(current.Name)!,
                request.TaxCode.OrKeep(current.TaxCode),
                request.Phone.IsSet ? PhoneNumber.CreateOptional(request.Phone.Value) : current.Phone,
                request.Email.IsSet ? EmailAddress.CreateOptional(request.Email.Value) : current.Email,
                request.Province.OrKeep(current.Province),
                request.District.OrKeep(current.District),
                request.Ward.OrKeep(current.Ward),
                request.Address.OrKeep(current.Address),
                isActive));

            var memberUserIds = activeChanged ? organization.Members.Select(m => m.UserId).ToList() : [];

            if (request.OwnerId is not { } ownerId)
            {
                return memberUserIds;
            }

            _ = await userRepository.GetByIdForShareAsync(ownerId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.User(ownerId));

            var ownerRole = await GetOrganizationRoleAsync(RoleSlugs.OrganizationAdmin, ct);
            var staffRole = request.KeepPreviousOwnerAsStaff
                ? await GetOrganizationRoleAsync(RoleSlugs.OrganizationStaff, ct)
                : null;

            var affected = organization.TransferOwnership(ownerId, ownerRole, staffRole, currentUserAccessor.RequiredUser.Id);

            logger.LogInformation(
                "Organization ownership transferred ({OrganizationId}, {OwnerId}, previous owners kept as staff: {KeepAsStaff})",
                id, ownerId, staffRole is not null);

            return memberUserIds.Union(affected).ToList();
        }, cancellationToken);

        // Committed: a caller that hangs up must not leave the members their old access until the cache expires
        await Task.WhenAll(affectedMemberUserIds.Select(userId => organizationMembershipCache.InvalidateAsync(userId, CancellationToken.None)));

        logger.LogInformation("Organization updated ({OrganizationId})", id);

        return await organizationQueries.GetAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Organization(id));
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var memberUserIds = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // FOR UPDATE waits for a PropertyService.CreateAsync in progress, which holds the row FOR SHARE
            var organization = await organizationRepository.GetAggregateForUpdateAsync(id, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Organization(id));

            if (await propertyRepository.ExistsByOrganizationIdAsync(id, ct))
            {
                logger.LogWarning("Delete organization failed: it still has properties ({OrganizationId})", id);
                throw new AppConflictException(
                    "Cannot delete an organization that still has properties — delete its properties first, or deactivate it");
            }

            // A deposit is often returned after its room and property are deleted, and no member could do it after this delete
            if (await depositReturnRepository.ExistsUnsettledDepositByOrganizationIdAsync(id, ct))
            {
                logger.LogWarning("Delete organization failed: it still has unsettled deposits ({OrganizationId})", id);
                throw new AppConflictException(
                    "Cannot delete an organization with unsettled deposits — complete their deposit returns, "
                    + "or cancel the deposit invoices that were never paid, first");
            }

            var userIds = organization.Members.Select(m => m.UserId).ToList();
            organizationRepository.SoftDelete(organization);
            return userIds;
        }, cancellationToken);

        await Task.WhenAll(memberUserIds.Select(userId => organizationMembershipCache.InvalidateAsync(userId, CancellationToken.None)));

        logger.LogInformation("Organization soft-deleted ({OrganizationId})", id);
    }

    private async Task<Role> GetOrganizationRoleAsync(string slug, CancellationToken cancellationToken) =>
        await roleRepository.GetBySlugAsync(slug, cancellationToken)
            ?? throw new AppInternalException($"Role '{slug}' not found - has RbacSeeder run?");
}
