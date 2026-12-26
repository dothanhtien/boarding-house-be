using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Application.Services.Security;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Media;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Services;

public class UserService(
    IUserRepository userRepository,
    ITenantProfileRepository tenantProfileRepository,
    ILeaseRepository leaseRepository,
    IOrganizationRepository organizationRepository,
    IEmailVerificationTokenRepository emailVerificationTokenRepository,
    IRoleRepository roleRepository,
    IPermissionService permissionService,
    IUserQueries userQueries,
    IUnitOfWork unitOfWork,
    IUserCache userCache,
    IMediaAttachmentService mediaAttachmentService,
    ICurrentUserAccessor currentUserAccessor,
    IPasswordHasher passwordHasher,
    IEmailVerificationService emailVerificationService,
    ILogger<UserService> logger) : IUserService
{
    public Task<PagedResult<UserResponse>> GetAllAsync(UserListQuery query, CancellationToken cancellationToken = default) =>
        userQueries.SearchAsync(query, Today, cancellationToken);

    public async Task<UserResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        await userQueries.GetAsync(id, Today, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.User(id));

    public async Task<UserResponse> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken = default)
    {
        var email = EmailAddress.CreateOptional(request.Email);
        var phone = PhoneNumber.CreateOptional(request.Phone);
        var maskedEmail = EmailAddress.Mask(email?.Value ?? "");
        var maskedPhone = PhoneNumber.Mask(phone?.Value ?? "");
        var platformRole = request.PlatformRoleId is { } roleId
            ? await GetAssignablePlatformRoleAsync(roleId, cancellationToken)
            : null;

        if (await userRepository.ExistsByEmailOrPhoneAsync(email?.Value, phone?.Value, cancellationToken))
        {
            logger.LogWarning("Create user failed: email or phone already in use ({Email}, {Phone})", maskedEmail, maskedPhone);
            throw new AppConflictException("Email or phone already in use");
        }

        var user = User.Register(
            email,
            phone,
            passwordHasher.Hash(request.Password),
            request.FullName,
            currentUserAccessor.User?.Id ?? SentinelActors.System,
            platformRole);

        VerificationEmail? confirmation;
        try
        {
            await userRepository.AddAsync(user, cancellationToken);
            confirmation = await emailVerificationService.StageAsync(user, MessageKind.EmailConfirmation, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            logger.LogWarning("Create user failed: email or phone already in use ({Email}, {Phone})", maskedEmail, maskedPhone);
            throw new AppConflictException("Email or phone already in use");
        }

        logger.LogInformation(
            "User created ({UserId}, {Email}, {Phone}, {PlatformRole})",
            user.Id, maskedEmail, maskedPhone, platformRole?.Slug);

        if (confirmation is not null)
        {
            emailVerificationService.Queue(confirmation);
        }

        return await GetSavedAsync(user.Id, cancellationToken);
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<UserResponse> GetSavedAsync(Guid id, CancellationToken cancellationToken) =>
        await userQueries.GetAsync(id, Today, cancellationToken)
            ?? throw new InvalidOperationException($"User {id} was not found after it was saved");

    private async Task<Role> GetAssignablePlatformRoleAsync(Guid roleId, CancellationToken cancellationToken)
    {
        var caller = currentUserAccessor.RequiredUser;
        if (!await permissionService.HasPermissionAsync(caller.Id, PermissionResources.Role, PermissionActions.Assign, cancellationToken))
        {
            logger.LogWarning("Create user failed: caller cannot assign roles ({CallerId}, {RoleId})", caller.Id, roleId);
            throw new AppForbiddenException("You do not have permission to assign roles");
        }

        return await roleRepository.GetByIdAsync(roleId, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Role(roleId));
    }

    public async Task<UserResponse> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken cancellationToken = default)
    {
        if (request.IsActive is { IsSet: true, Value: false })
        {
            EnsureNotCaller(id, "You cannot deactivate your own account");
        }

        VerificationEmail? newEmailLink;
        try
        {
            // Locked like EmailVerificationService.VerifyAsync, token then user: a verification committed after an
            // unlocked read would survive a change of email, as EF only writes EmailVerifiedAt if this read saw it set
            newEmailLink = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                await emailVerificationTokenRepository.GetByUserIdForUpdateAsync(id, ct);
                var user = await userRepository.GetByIdForUpdateAsync(id, ct)
                    ?? throw new AppNotFoundException(NotFoundMessages.User(id));
                var previousEmail = user.Email;

                if (request.Email.IsSet)
                {
                    var email = EmailAddress.Create(request.Email.Value!);
                    var maskedEmail = email.Masked;

                    if (email.Value != user.Email &&
                        await userRepository.ExistsByEmailExcludingUserAsync(email.Value, user.Id, ct))
                    {
                        logger.LogWarning("Update user failed: email already in use ({Email})", maskedEmail);
                        throw new AppConflictException("Email already in use");
                    }

                    user.ChangeEmail(email);
                }

                if (request.Phone.IsSet)
                {
                    var phone = PhoneNumber.CreateOptional(request.Phone.Value);

                    if (phone is not null &&
                        phone.Value != user.Phone &&
                        await userRepository.ExistsByPhoneExcludingUserAsync(phone.Value, user.Id, ct))
                    {
                        logger.LogWarning("Update user failed: phone already in use ({UserId})", id);
                        throw new AppConflictException("Phone already in use");
                    }

                    user.ChangePhone(phone);
                }

                request.FullName.ApplyIfSet(v => user.Rename(v!));
                request.IsActive.ApplyIfSet(v => user.SetActive(v, DateTimeOffset.UtcNow));

                if (user.Email == previousEmail)
                {
                    return null;
                }

                var kind = user.EmailVerificationRequired ? MessageKind.EmailVerification : MessageKind.EmailConfirmation;
                return await emailVerificationService.StageAsync(user, kind, ct);
            }, cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            logger.LogWarning("Update user failed: email or phone already in use ({UserId})", id);
            throw new AppConflictException("Email or phone already in use");
        }

        await userCache.InvalidateAsync(id, CancellationToken.None);

        logger.LogInformation("User updated ({UserId})", id);

        if (newEmailLink is not null)
        {
            emailVerificationService.Queue(newEmailLink);
        }

        return await GetSavedAsync(id, cancellationToken);
    }

    public async Task<UserResponse> UpdateProfileAsync(Guid id, UpdateMyProfileRequest request, CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.User(id));

        request.FullName.ApplyIfSet(v => user.Rename(v!));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await userCache.InvalidateAsync(id, CancellationToken.None);

        logger.LogInformation("Profile updated ({UserId})", id);

        return await GetSavedAsync(id, cancellationToken);
    }

    public async Task<UserResponse> UpdateAvatarAsync(Guid id, IFileUpload file, CancellationToken cancellationToken = default)
    {
        if (!await userRepository.ExistsAsync(id, cancellationToken))
        {
            throw new AppNotFoundException(NotFoundMessages.User(id));
        }

        var change = await mediaAttachmentService.StageReplaceAsync(
            MediaAssetEntityType.UserAvatar,
            id,
            file,
            $"users/{id}",
            organizationId: null,
            cancellationToken);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueIndexNames.MediaAssetEntityTypeEntityId)
        {
            await mediaAttachmentService.DiscardAsync(change);
            logger.LogWarning("Update user avatar failed: avatar changed concurrently ({UserId})", id);
            throw new AppConflictException("Avatar was changed by another request, please try again");
        }
        catch
        {
            await mediaAttachmentService.DiscardAsync(change);
            throw;
        }

        await mediaAttachmentService.CompleteAsync(change);

        logger.LogInformation("User avatar updated ({UserId})", id);

        return await GetSavedAsync(id, cancellationToken);
    }

    public async Task DeleteAvatarAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if (!await userRepository.ExistsAsync(id, cancellationToken))
        {
            throw new AppNotFoundException(NotFoundMessages.User(id));
        }

        var change = await mediaAttachmentService.StageRemoveAsync(MediaAssetEntityType.UserAvatar, id, cancellationToken);
        if (change == MediaAttachmentChange.None)
        {
            return;
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueIndexNames.MediaAssetEntityTypeEntityId)
        {
            await mediaAttachmentService.DiscardAsync(change);
            logger.LogWarning("Remove user avatar failed: avatar changed concurrently ({UserId})", id);
            throw new AppConflictException("Avatar was changed by another request, please try again");
        }
        catch
        {
            await mediaAttachmentService.DiscardAsync(change);
            throw;
        }

        await mediaAttachmentService.CompleteAsync(change);

        logger.LogInformation("User avatar removed ({UserId})", id);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        EnsureNotCaller(id, "You cannot delete your own account");

        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // FOR UPDATE waits for a lease or an organization being created with this user, which holds the row FOR SHARE
            var user = await userRepository.GetByIdForUpdateAsync(id, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.User(id));

            if (await organizationRepository.ExistsOwnedByUserAsync(id, ct))
            {
                logger.LogWarning("Delete user failed: user owns an organization ({UserId})", id);
                throw new AppConflictException("Cannot delete a user who owns an organization — transfer the ownership first");
            }

            if (await leaseRepository.ExistsOpenStayByUserIdAsync(id, Today, ct))
            {
                logger.LogWarning("Delete user failed: user is a tenant of an open lease ({UserId})", id);
                throw new AppConflictException(
                    "Cannot delete a tenant of a draft or active lease — end the lease or record the move-out first");
            }

            userRepository.SoftDelete(user);

            var tenantProfile = await tenantProfileRepository.GetByUserIdAsync(id, ct);
            if (tenantProfile is not null)
            {
                tenantProfileRepository.SoftDelete(tenantProfile);
            }
        }, cancellationToken);

        await userCache.InvalidateAsync(id, CancellationToken.None);

        logger.LogInformation("User soft-deleted ({UserId})", id);
    }

    private void EnsureNotCaller(Guid id, string message)
    {
        if (currentUserAccessor.User?.Id == id)
        {
            throw new AppConflictException(message);
        }
    }
}
