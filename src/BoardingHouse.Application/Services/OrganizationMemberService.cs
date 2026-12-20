using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Mappings;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Organizations;

namespace BoardingHouse.Application.Services;

public class OrganizationMemberService(
    IOrganizationRepository organizationRepository,
    IUserRepository userRepository,
    IRoleRepository roleRepository,
    IOrganizationQueries organizationQueries,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    IOrganizationScopeAccessor organizationScopeAccessor,
    IOrganizationMembershipCache organizationMembershipCache,
    ILogger<OrganizationMemberService> logger) : IOrganizationMemberService
{
    public async Task<PagedResult<OrganizationMemberResponse>> GetByOrganizationIdAsync(
        Guid organizationId, OrganizationMemberListQuery query, CancellationToken cancellationToken = default)
    {
        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.OrganizationMember, PermissionActions.Read, cancellationToken: cancellationToken);

        await EnsureOrganizationExistsAsync(organizationId, cancellationToken);

        return await organizationQueries.SearchMembersAsync(organizationId, query, cancellationToken);
    }

    public async Task<OrganizationMemberResponse> AddAsync(
        Guid organizationId,
        AddOrganizationMemberRequest request,
        CancellationToken cancellationToken = default)
    {
        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.OrganizationMember, PermissionActions.Create, cancellationToken: cancellationToken);

        try
        {
            var (member, user, role) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var organization = await GetAggregateForUpdateAsync(organizationId, ct);
                var user = await userRepository.GetByIdForShareAsync(request.UserId, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.User(request.UserId));
                var role = await GetRoleAsync(request.RoleId, ct);
                var member = organization.AddMember(request.UserId, role, currentUserAccessor.RequiredUser.Id);

                return (member, user, role);
            }, cancellationToken);

            await organizationMembershipCache.InvalidateAsync(request.UserId, cancellationToken);

            logger.LogInformation("Organization member added ({OrganizationId}, {MemberId})", organizationId, member.Id);

            return member.ToResponse(user, role);
        }
        catch (UniqueConstraintViolationException)
        {
            logger.LogWarning("Add organization member failed: user already a member ({OrganizationId}, {UserId})", organizationId, request.UserId);
            throw new AppConflictException("User is already a member of this organization");
        }
    }

    public async Task<OrganizationMemberResponse> UpdateRoleAsync(
        Guid organizationId,
        Guid memberId,
        UpdateOrganizationMemberRequest request,
        CancellationToken cancellationToken = default)
    {
        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.OrganizationMember, PermissionActions.Update, cancellationToken: cancellationToken);

        var (member, role) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var organization = await GetAggregateForUpdateAsync(organizationId, ct);
            var ownerRole = await GetOwnerRoleAsync(ct);
            var role = await GetRoleAsync(request.RoleId, ct);

            return (organization.ChangeMemberRole(memberId, role, ownerRole.Id), role);
        }, cancellationToken);

        await organizationMembershipCache.InvalidateAsync(member.UserId, cancellationToken);

        logger.LogInformation("Organization member role updated ({OrganizationId}, {MemberId})", organizationId, memberId);

        var user = await userRepository.GetByIdAsync(member.UserId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.User(member.UserId));

        return member.ToResponse(user, role);
    }

    public async Task RemoveAsync(Guid organizationId, Guid memberId, CancellationToken cancellationToken = default)
    {
        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.OrganizationMember, PermissionActions.Delete, cancellationToken: cancellationToken);

        var member = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var organization = await GetAggregateForUpdateAsync(organizationId, ct);
            var ownerRole = await GetOwnerRoleAsync(ct);

            return organization.RemoveMember(memberId, ownerRole.Id);
        }, cancellationToken);

        await organizationMembershipCache.InvalidateAsync(member.UserId, cancellationToken);

        logger.LogInformation("Organization member removed ({OrganizationId}, {MemberId})", organizationId, memberId);
    }

    private async Task EnsureOrganizationExistsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if (!await organizationRepository.ExistsAsync(organizationId, cancellationToken))
        {
            throw new AppNotFoundException(NotFoundMessages.Organization(organizationId));
        }
    }

    private async Task<Organization> GetAggregateForUpdateAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await organizationRepository.GetAggregateForUpdateAsync(organizationId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Organization(organizationId));

    private async Task<Role> GetOwnerRoleAsync(CancellationToken cancellationToken) =>
        await roleRepository.GetBySlugAsync(RoleSlugs.OrganizationAdmin, cancellationToken)
            ?? throw new AppInternalException($"Role '{RoleSlugs.OrganizationAdmin}' not found - has RbacSeeder run?");

    private async Task<Role> GetRoleAsync(Guid roleId, CancellationToken cancellationToken) =>
        await roleRepository.GetByIdAsync(roleId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Role(roleId));
}
