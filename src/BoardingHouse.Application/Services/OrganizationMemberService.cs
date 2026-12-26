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
using BoardingHouse.Application.Services.Throttling;
using BoardingHouse.Domain.Common;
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
    IAttemptLimiter attemptLimiter,
    ILogger<OrganizationMemberService> logger) : IOrganizationMemberService
{
    public const int LookupLimit = 60;
    public static readonly TimeSpan LookupWindow = TimeSpan.FromHours(1);

    public async Task<PagedResult<OrganizationMemberResponse>> GetByOrganizationIdAsync(
        Guid organizationId, OrganizationMemberListQuery query, CancellationToken cancellationToken = default)
    {
        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.OrganizationMember, PermissionActions.Read, cancellationToken: cancellationToken);

        await EnsureOrganizationExistsAsync(organizationId, cancellationToken);

        return await organizationQueries.SearchMembersAsync(organizationId, query, cancellationToken);
    }

    public async Task<OrganizationMemberCandidateResponse> LookupAsync(
        Guid organizationId, OrganizationMemberLookupQuery query, CancellationToken cancellationToken = default)
    {
        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.OrganizationMember, PermissionActions.Create, cancellationToken: cancellationToken);

        var loggedInUserId = currentUserAccessor.RequiredUser.Id;
        var attempt = await attemptLimiter.TryAcquireAsync(
            $"organization-member:lookup:{loggedInUserId}", LookupLimit, LookupWindow, cancellationToken);
        if (!attempt.Allowed)
        {
            logger.LogWarning("Organization member lookup rejected: lookup limit reached ({UserId})", loggedInUserId);
            throw new AppTooManyRequestsException("Too many member lookups, please try again later", attempt.RetryAfter);
        }

        await EnsureOrganizationExistsAsync(organizationId, cancellationToken);

        return await organizationQueries.FindMemberCandidateAsync(
                organizationId, PhoneNumber.Normalize(query.Phone), EmailAddress.Normalize(query.Email), cancellationToken)
            ?? throw new AppNotFoundException("No user matches this phone or email");
    }

    public async Task<OrganizationMemberResponse> AddAsync(
        Guid organizationId,
        AddOrganizationMemberRequest request,
        CancellationToken cancellationToken = default)
    {
        var scope = await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.OrganizationMember, PermissionActions.Create, cancellationToken: cancellationToken);

        try
        {
            var (member, user, role) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var organization = await GetAggregateForUpdateAsync(organizationId, ct);
                var user = await userRepository.GetByIdForShareAsync(request.UserId, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.User(request.UserId));
                var role = request.RoleId is { } roleId
                    ? await GetRoleAsync(roleId, ct)
                    : await GetSeededRoleAsync(RoleSlugs.OrganizationStaff, ct);
                EnsureAssignable(role, scope);
                var member = organization.AddMember(request.UserId, role, currentUserAccessor.RequiredUser.Id);

                return (member, user, role);
            }, cancellationToken);

            await organizationMembershipCache.InvalidateAsync(request.UserId, CancellationToken.None);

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
        var scope = await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.OrganizationMember, PermissionActions.Update, cancellationToken: cancellationToken);

        var (member, user, role) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var organization = await GetAggregateForUpdateAsync(organizationId, ct);
            var ownerRole = await GetSeededRoleAsync(RoleSlugs.OrganizationAdmin, ct);
            var role = await GetRoleAsync(request.RoleId, ct);
            EnsureAssignable(role, scope);

            var member = organization.ChangeMemberRole(memberId, role, ownerRole.Id);

            // FOR SHARE makes UserService.DeleteAsync wait, so it cannot delete a user who is becoming an owner
            var user = await userRepository.GetByIdForShareAsync(member.UserId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.User(member.UserId));

            return (member, user, role);
        }, cancellationToken);

        await organizationMembershipCache.InvalidateAsync(member.UserId, CancellationToken.None);

        logger.LogInformation("Organization member role updated ({OrganizationId}, {MemberId})", organizationId, memberId);

        return member.ToResponse(user, role);
    }

    public async Task RemoveAsync(Guid organizationId, Guid memberId, CancellationToken cancellationToken = default)
    {
        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.OrganizationMember, PermissionActions.Delete, cancellationToken: cancellationToken);

        var member = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var organization = await GetAggregateForUpdateAsync(organizationId, ct);
            var ownerRole = await GetSeededRoleAsync(RoleSlugs.OrganizationAdmin, ct);

            return organization.RemoveMember(memberId, ownerRole.Id);
        }, cancellationToken);

        await organizationMembershipCache.InvalidateAsync(member.UserId, CancellationToken.None);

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

    private async Task<Role> GetSeededRoleAsync(string slug, CancellationToken cancellationToken) =>
        await roleRepository.GetBySlugAsync(slug, cancellationToken)
            ?? throw new AppInternalException($"Role '{slug}' not found - has RbacSeeder run?");

    // An owner cannot be changed or removed through these endpoints (Organization.RequiredNonOwnerMember)
    // so an organization admin handing out the role would create a co-owner nobody below the platform can take back.
    private static void EnsureAssignable(Role role, OrganizationScope scope)
    {
        if (role.Slug == RoleSlugs.OrganizationAdmin && !scope.IsUnrestricted)
        {
            throw new AppValidationException("Only a platform administrator can assign the organization owner role");
        }
    }

    private async Task<Role> GetRoleAsync(Guid roleId, CancellationToken cancellationToken) =>
        await roleRepository.GetByIdAsync(roleId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Role(roleId));
}
