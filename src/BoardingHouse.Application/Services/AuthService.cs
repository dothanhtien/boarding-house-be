using Microsoft.Extensions.Options;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Authentication;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Application.Services.Security;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Services;

public class AuthService(
    IUserRepository userRepository,
    IRefreshTokenRepository refreshTokenRepository,
    IUserQueries userQueries,
    IUnitOfWork unitOfWork,
    ITokenService tokenService,
    IPasswordHasher passwordHasher,
    IEmailVerificationService emailVerificationService,
    LoginThrottle loginThrottle,
    IUserCache userCache,
    IOptions<AuthOptions> authOptions,
    ILogger<AuthService> logger) : IAuthService
{
    public const string EmailNotVerifiedMessage = "Email is not verified";
    public const string TooManyFailedLoginsMessage = "Too many failed sign-in attempts, please try again later";
    public const string WrongCurrentPasswordMessage = "Current password is incorrect";
    public const string InvalidRefreshTokenMessage = "Invalid refresh token";
    public const string RevokedRefreshTokenMessage = "Refresh token has been revoked; please log in again";

    public async Task<UserResponse> RegisterAsync(RegisterRequest request, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var email = EmailAddress.CreateOptional(request.Email);
        var phone = PhoneNumber.CreateOptional(request.Phone);
        var maskedEmail = EmailAddress.Mask(email?.Value ?? "");
        var maskedPhone = PhoneNumber.Mask(phone?.Value ?? "");

        if (await userRepository.ExistsByEmailOrPhoneAsync(email?.Value, phone?.Value, cancellationToken))
        {
            logger.LogWarning("Registration failed: email or phone already in use ({Email}, {Phone})", maskedEmail, maskedPhone);
            throw new AppConflictException("Email or phone already in use");
        }

        var user = User.Register(
            email,
            phone,
            passwordHasher.Hash(request.Password),
            request.FullName,
            SentinelActors.SelfRegistration,
            requireEmailVerification: authOptions.Value.RequireEmailVerification);

        await userRepository.AddAsync(user, cancellationToken);
        var verification = user.IsAwaitingEmailVerification
            ? await emailVerificationService.StageAsync(user, MessageKind.EmailVerification, cancellationToken)
            : null;
        await unitOfWork.SaveChangesAsync(cancellationToken);

        logger.LogInformation("User registered ({UserId}, {Email}, {Phone})", user.Id, maskedEmail, maskedPhone);

        if (verification is not null)
        {
            // The account is committed: a client that hangs up during the limit check must not turn the registration
            // into an error
            await emailVerificationService.QueueAfterRegistrationAsync(verification, ipAddress, CancellationToken.None);
        }

        return await GetSavedAsync(user.Id, cancellationToken);
    }

    public async Task<UserResponse> GetCurrentUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await userQueries.GetAsync(userId, Today, cancellationToken)
            ?? throw new AppUnauthorizedException("Current user is not set on an authenticated request");
    }

    public async Task<(UserResponse User, AuthTokens Tokens)> LoginAsync(
        LoginRequest request,
        string? ipAddress,
        string? userAgent,
        CancellationToken cancellationToken = default)
    {
        var isEmail = LoginRequest.IsEmail(request.Identifier);
        var identifier = isEmail ? request.Identifier.Trim() : PhoneNumber.Normalize(request.Identifier)!;
        var maskedIdentifier = isEmail ? EmailAddress.Mask(identifier) : PhoneNumber.Mask(identifier);

        var attempt = await loginThrottle.TryBeginAsync(identifier, ipAddress, cancellationToken);
        if (!attempt.Allowed)
        {
            logger.LogWarning("Login refused: too many failed attempts for {Identifier} from {IpAddress}", maskedIdentifier, ipAddress);
            throw new AppTooManyRequestsException(TooManyFailedLoginsMessage, attempt.RetryAfter);
        }

        var user = isEmail
            ? await userRepository.GetByEmailAsync(identifier, cancellationToken)
            : await userRepository.GetByPhoneAsync(identifier, cancellationToken);

        if (user is null
            || !passwordHasher.Verify(request.Password, user.PasswordHash)
            || !user.IsActive)
        {
            logger.LogWarning("Login failed for {Identifier} from {IpAddress}", maskedIdentifier, ipAddress);
            throw new AppUnauthorizedException("Email/phone or password is invalid");
        }

        await loginThrottle.SucceededAsync(identifier, ipAddress, CancellationToken.None);

        // After the password check: only the account's owner learns that it is waiting for verification
        if (isEmail && user.IsAwaitingEmailVerification)
        {
            logger.LogWarning("Login refused: email not verified ({UserId})", user.Id);
            throw new AppForbiddenException(EmailNotVerifiedMessage) { ErrorCode = ErrorCodes.EmailNotVerified };
        }

        // Checked again under the lock: a reset or deactivation committed since the check has already revoked every
        // token, so a token issued now would outlive it
        var checkedPasswordHash = user.PasswordHash;
        var tokens = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var lockedUser = await userRepository.GetByIdForUpdateAsync(user.Id, ct);
            if (lockedUser is not { IsActive: true } || lockedUser.PasswordHash != checkedPasswordHash)
            {
                logger.LogWarning("Login refused: user {UserId} changed after the password check", user.Id);
                throw new AppUnauthorizedException("Email/phone or password is invalid");
            }

            lockedUser.RecordLogin(DateTimeOffset.UtcNow);
            return await IssueTokensAsync(lockedUser, null, ipAddress, userAgent, DateTimeOffset.UtcNow, ct);
        }, cancellationToken);

        logger.LogInformation("User {UserId} logged in from {IpAddress}", user.Id, ipAddress);

        var response = await GetSavedAsync(user.Id, cancellationToken);

        return (response, tokens);
    }

    public async Task<AuthTokens> RefreshTokenAsync(
        string refreshToken,
        string? ipAddress,
        string? userAgent,
        CancellationToken cancellationToken = default)
    {
        var tokenHash = tokenService.HashToken(refreshToken);
        var userId = await refreshTokenRepository.GetUserIdByTokenHashAsync(tokenHash, cancellationToken);

        if (userId is null)
        {
            logger.LogWarning("Refresh token failed: token not found ({IpAddress})", ipAddress);
            throw new AppUnauthorizedException(InvalidRefreshTokenMessage);
        }

        // User, then token, like a password change: a refresh racing it then finds its token already revoked
        var (tokens, failure) = await unitOfWork.ExecuteInTransactionAsync<(AuthTokens?, string?)>(async ct =>
        {
            var user = await userRepository.GetByIdForUpdateAsync(userId.Value, ct);
            var token = await refreshTokenRepository.GetByTokenHashForUpdateAsync(tokenHash, ct);
            var now = DateTimeOffset.UtcNow;

            if (token is null || user is not { IsActive: true })
            {
                logger.LogWarning("Refresh token failed: user {UserId} is inactive or gone", userId);
                return (null, InvalidRefreshTokenMessage);
            }

            if (token.IsRevoked)
            {
                // Ended by a logout, a password change or a deactivation: old, not copied; revoking the chain would end
                // the new session
                if (token.RevokedReason == RevokedReason.Rotation)
                {
                    var gracePeriod = authOptions.Value.RefreshTokenReuseGracePeriod;
                    var replacement = token.WasRotatedWithin(gracePeriod, now) && token.ReplacedById is { } replacementId
                        ? await refreshTokenRepository.GetByIdAsync(replacementId, ct)
                        : null;

                    // Tabs sharing the cookie, or a retry after a timeout, send the same token again: no theft while
                    // its replacement is active (a password change cannot end it meanwhile: it waits for this lock)
                    if (replacement is not null
                        && !replacement.IsRevoked
                        && !replacement.IsExpiredAt(now)
                        && token.CanBeReissuedWithin(gracePeriod, now))
                    {
                        logger.LogInformation(
                            "Refresh token of user {UserId} reused within the grace period; issuing another session", user.Id);
                        var reissued = await IssueTokensAsync(
                            user, (hash, expiresAt) => token.Reissue(hash, expiresAt, ipAddress, userAgent, now),
                            ipAddress, userAgent, now, ct);
                        return (reissued, null);
                    }

                    // Replacement ended on purpose (logout, password change, deactivation): a late copy, not theft;
                    // revoking the chain would end the session a password change just issued
                    if (replacement is { IsRevoked: true, RevokedReason: not RevokedReason.Rotation })
                    {
                        logger.LogInformation(
                            "Refresh token of user {UserId} sent again after its replacement was ended", user.Id);
                        return (null, RevokedRefreshTokenMessage);
                    }

                    logger.LogWarning(
                        "Refresh token reuse detected for user {UserId}; revoking active token chain ({IpAddress})",
                        user.Id, ipAddress);

                    foreach (var activeToken in await refreshTokenRepository.GetActiveByUserIdAsync(user.Id, ct))
                    {
                        activeToken.Revoke(RevokedReason.Suspicious, now);
                    }
                }

                return (null, RevokedRefreshTokenMessage);
            }

            if (token.IsExpiredAt(now))
            {
                logger.LogWarning("Refresh token failed: token expired for user {UserId}", user.Id);
                return (null, "Refresh token has expired");
            }

            var rotated = await IssueTokensAsync(
                user, (hash, expiresAt) => token.RotateTo(hash, expiresAt, ipAddress, userAgent, now),
                ipAddress, userAgent, now, ct);
            return (rotated, null);
        }, cancellationToken);

        if (tokens is null)
        {
            throw new AppUnauthorizedException(failure!);
        }

        logger.LogInformation("Refresh token rotated for user {UserId}", userId);

        return tokens;
    }

    public async Task LogoutAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        var tokenHash = tokenService.HashToken(refreshToken);
        var userId = await refreshTokenRepository.GetUserIdByTokenHashAsync(tokenHash, cancellationToken);

        if (userId is null)
        {
            return;
        }

        // User, then token, like a refresh: a logout loading the token unlocked could overwrite a rotation it raced
        var loggedOut = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await userRepository.GetByIdForUpdateAsync(userId.Value, ct);
            var token = await refreshTokenRepository.GetByTokenHashForUpdateAsync(tokenHash, ct);
            var now = DateTimeOffset.UtcNow;

            if (token is null)
            {
                return false;
            }

            if (!token.IsRevoked)
            {
                token.Revoke(RevokedReason.Logout, now);
                return true;
            }

            // Refreshed just before by this or another tab sharing the cookie: the browser may hold any successor
            if (!token.WasRotatedWithin(authOptions.Value.RefreshTokenReuseGracePeriod, now))
            {
                return false;
            }

            var successors = await refreshTokenRepository.GetActiveSuccessorsAsync(token, ct);
            foreach (var successor in successors)
            {
                successor.Revoke(RevokedReason.Logout, now);
            }

            return successors.Count > 0;
        }, cancellationToken);

        if (loggedOut)
        {
            logger.LogInformation("User {UserId} logged out", userId);
        }
    }

    public async Task<AuthTokens> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        string? ipAddress,
        string? userAgent,
        CancellationToken cancellationToken = default)
    {
        var identifier = LoginThrottle.UserIdentifier(userId);
        var attempt = await loginThrottle.TryBeginAsync(identifier, ipAddress, cancellationToken);
        if (!attempt.Allowed)
        {
            logger.LogWarning("Password change refused: too many wrong current passwords ({UserId}, {IpAddress})", userId, ipAddress);
            throw new AppTooManyRequestsException(TooManyFailedLoginsMessage, attempt.RetryAfter);
        }

        // In finally: a failure after the right password (cancelled request, database) is not a wrong password
        var passwordWasRight = false;
        AuthTokens? tokens;
        try
        {
            tokens = await unitOfWork.ExecuteInTransactionAsync<AuthTokens?>(async ct =>
            {
                var user = await userRepository.GetByIdForUpdateAsync(userId, ct);

                // Checked again under the lock: a deactivation committed since the JWT check has already revoked every
                // token, so a token issued now would outlive it
                if (user is not { IsActive: true })
                {
                    throw new AppUnauthorizedException("Current user is not set on an authenticated request");
                }

                if (!passwordHasher.Verify(request.CurrentPassword, user.PasswordHash))
                {
                    return null;
                }

                passwordWasRight = true;
                var now = DateTimeOffset.UtcNow;
                user.ChangePassword(passwordHasher.Hash(request.NewPassword), now);
                return await IssueTokensAsync(user, null, ipAddress, userAgent, now, ct);
            }, cancellationToken);
        }
        finally
        {
            if (passwordWasRight)
            {
                await loginThrottle.SucceededAsync(identifier, ipAddress, CancellationToken.None);
            }
        }

        if (tokens is null)
        {
            logger.LogWarning("Password change failed: wrong current password ({UserId})", userId);
            throw new AppValidationException(
                WrongCurrentPasswordMessage,
                new Dictionary<string, string[]> { ["currentPassword"] = [WrongCurrentPasswordMessage] });
        }

        await userCache.InvalidateAsync(userId, CancellationToken.None);

        logger.LogInformation("Password changed ({UserId}, {IpAddress})", userId, ipAddress);

        return tokens;
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<UserResponse> GetSavedAsync(Guid id, CancellationToken cancellationToken) =>
        await userQueries.GetAsync(id, Today, cancellationToken)
            ?? throw new InvalidOperationException($"User {id} was not found after it was saved");

    private async Task<AuthTokens> IssueTokensAsync(
        User user,
        Func<string, DateTimeOffset, RefreshToken>? issueFrom,
        string? ipAddress,
        string? userAgent,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var newRefreshToken = tokenService.GenerateRefreshToken();
        var newHash = tokenService.HashToken(newRefreshToken);
        var newExpiresAt = now.Add(tokenService.RefreshTokenLifetime);
        await refreshTokenRepository.AddAsync(
            issueFrom?.Invoke(newHash, newExpiresAt)
                ?? RefreshToken.Issue(user.Id, newHash, newExpiresAt, ipAddress, userAgent, now),
            ct);

        var (accessToken, accessTokenExpiresAt) = tokenService.GenerateAccessToken(user);
        return new AuthTokens(accessToken, accessTokenExpiresAt, newRefreshToken, newExpiresAt);
    }
}
