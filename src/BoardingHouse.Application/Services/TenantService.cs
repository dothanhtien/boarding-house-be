using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Tenants;
using BoardingHouse.Application.DTOs.TenantProfiles;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Security;
using BoardingHouse.Application.Services.Throttling;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Messaging;
using BoardingHouse.Application.Mappings;

namespace BoardingHouse.Application.Services;

public class TenantService(
    IUserRepository userRepository,
    ITenantProfileRepository tenantProfileRepository,
    ILeaseRepository leaseRepository,
    IOrganizationRepository organizationRepository,
    ITenantProfileService tenantProfileService,
    ITenantQueries tenantQueries,
    IUnitOfWork unitOfWork,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentUserAccessor currentUserAccessor,
    ICurrentOrganizationAccessor currentOrganizationAccessor,
    IAttemptLimiter attemptLimiter,
    IPasswordHasher passwordHasher,
    IEmailVerificationService emailVerificationService,
    ILogger<TenantService> logger) : ITenantService
{
    public const int LookupLimit = 60;
    public static readonly TimeSpan LookupWindow = TimeSpan.FromHours(1);

    private const string DuplicateUserMessage = "A user with this phone or email already exists - use tenant lookup";

    public async Task<TenantLookupResponse> LookupAsync(TenantLookupQuery query, CancellationToken cancellationToken = default)
    {
        var loggedInUserId = currentUserAccessor.RequiredUser.Id;

        var attempt = await attemptLimiter.TryAcquireAsync(
            $"tenant:lookup:{loggedInUserId}", LookupLimit, LookupWindow, cancellationToken);
        if (!attempt.Allowed)
        {
            logger.LogWarning("Tenant lookup rejected: lookup limit reached ({UserId})", loggedInUserId);
            throw new AppTooManyRequestsException("Too many tenant lookups, please try again later", attempt.RetryAfter);
        }

        var phone = PhoneNumber.Normalize(query.Phone);
        var user = (phone is not null
            ? await userRepository.GetByPhoneAsync(phone, cancellationToken)
            : await userRepository.GetByEmailAsync(EmailAddress.Normalize(query.Email)!, cancellationToken)) ?? throw new AppNotFoundException("No user matches this phone or email");

        return new TenantLookupResponse
        {
            Id = user.Id,
            FullName = user.FullName,
            MaskedPhone = string.IsNullOrEmpty(user.Phone) ? null : PhoneNumber.Mask(user.Phone),
            MaskedEmail = user.Email is null ? null : EmailAddress.Mask(user.Email),
            EmailVerified = user.EmailVerifiedAt is not null,
            HasTenantProfile = await tenantProfileRepository.ExistsByUserIdAsync(user.Id, cancellationToken),
            IsActive = user.IsActive
        };
    }

    public async Task<TenantResponse> CreateAsync(CreateTenantRequest request, CancellationToken cancellationToken = default)
    {
        var organizationId = request.OrganizationId ?? currentOrganizationAccessor.OrganizationId
            ?? throw new AppValidationException("OrganizationId is required — pass it explicitly or set the X-Organization-Id header");

        if (!await organizationRepository.ExistsAsync(organizationId, cancellationToken))
        {
            throw new AppNotFoundException(NotFoundMessages.Organization(organizationId));
        }

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.Tenant, PermissionActions.Create, cancellationToken: cancellationToken);

        var phone = PhoneNumber.CreateOptional(request.Phone);
        var email = EmailAddress.CreateOptional(request.Email);

        if (await userRepository.ExistsByEmailOrPhoneAsync(email?.Value, phone?.Value, cancellationToken))
        {
            logger.LogWarning("Create tenant failed: phone or email already in use (organization {OrganizationId})", organizationId);
            throw new AppConflictException(DuplicateUserMessage);
        }

        try
        {
            var (user, profile, confirmation) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                var created = User.Register(email, phone, passwordHasher.Hash(request.Password), request.FullName, currentUserAccessor.RequiredUser.Id);

                await userRepository.AddAsync(created, ct);

                var createdProfile = request.Profile is null
                    ? null
                    : await tenantProfileService.UpsertAsync(created.Id, request.Profile, ct);

                var confirmationEmail = await emailVerificationService.StageAsync(created, MessageKind.EmailConfirmation, ct);

                return (created, createdProfile, confirmationEmail);
            }, cancellationToken);

            logger.LogInformation("Tenant created ({UserId}, organization {OrganizationId})", user.Id, organizationId);

            if (confirmation is not null)
            {
                emailVerificationService.Queue(confirmation);
            }

            return user.ToNewTenantResponse(profile);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName is UniqueIndexNames.UserEmail or UniqueIndexNames.UserPhone)
        {
            logger.LogWarning("Create tenant failed: phone or email already in use (organization {OrganizationId})", organizationId);
            throw new AppConflictException(DuplicateUserMessage);
        }
    }

    public async Task<PagedResult<TenantListItemResponse>> GetAllAsync(
        TenantListQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = query.OrganizationId ?? currentOrganizationAccessor.OrganizationId;

        var scope = await organizationScopeAccessor.GetScopeAsync(
            PermissionResources.Tenant, PermissionActions.Read, cancellationToken);

        if (organizationId is not null)
        {
            scope.EnsureAllows(organizationId.Value);
        }

        var allowedOrganizationIds = organizationId is null && !scope.IsUnrestricted ? scope.OrganizationIds : null;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        return await tenantQueries.SearchAsync(query, organizationId, allowedOrganizationIds, today, cancellationToken);
    }

    public async Task<TenantResponse> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var scope = await organizationScopeAccessor.GetScopeAsync(PermissionResources.Tenant, PermissionActions.Read, cancellationToken);

        var tenant = await tenantQueries.GetAsync(userId, scope.IsUnrestricted ? null : scope.OrganizationIds, cancellationToken);

        if (tenant is null || (tenant.Leases.Count == 0 && !scope.IsUnrestricted))
        {
            throw new AppNotFoundException(NotFoundMessages.Tenant(userId));
        }

        return tenant;
    }

    public async Task<TenantProfileResponse> UpdateProfileAsync(
        Guid userId, UpdateTenantProfileRequest request, CancellationToken cancellationToken = default)
    {
        var scope = await organizationScopeAccessor.GetScopeAsync(
            PermissionResources.Tenant, PermissionActions.Update, cancellationToken);

        var profile = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            _ = await userRepository.GetByIdForShareAsync(userId, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Tenant(userId));

            if (!scope.IsUnrestricted
                && !await leaseRepository.ExistsTenantInOrganizationsAsync(userId, scope.OrganizationIds, ct))
            {
                throw new AppNotFoundException(NotFoundMessages.Tenant(userId));
            }

            return await tenantProfileService.UpsertAsync(userId, request, ct);
        }, cancellationToken);

        logger.LogInformation("Tenant profile updated by staff ({UserId})", userId);

        return profile;
    }
}
