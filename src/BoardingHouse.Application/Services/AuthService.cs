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
            // The account is committed: a client that hangs up mid-send must not turn the registration into an error
            await emailVerificationService.SendAfterRegistrationAsync(verification, ipAddress, CancellationToken.None);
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

        var attempt = await loginThrottle.CheckAsync(identifier, ipAddress, cancellationToken);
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
            // Not cancellable: a client that hangs up right after a wrong password must still be counted
            await loginThrottle.RecordFailureAsync(identifier, ipAddress, CancellationToken.None);
            logger.LogWarning("Login failed for {Identifier} from {IpAddress}", maskedIdentifier, ipAddress);
            throw new AppUnauthorizedException("Email/phone or password is invalid");
        }

        // After the password check: only the account's owner learns that it is waiting for verification
        if (isEmail && user.IsAwaitingEmailVerification)
        {
            logger.LogWarning("Login refused: email not verified ({UserId})", user.Id);
            throw new AppForbiddenException(EmailNotVerifiedMessage) { ErrorCode = ErrorCodes.EmailNotVerified };
        }

        // Locked: the release job may be deleting this account now: a login that loses the race gets no tokens
        var tokens = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var lockedUser = await userRepository.GetByIdForUpdateAsync(user.Id, ct)
                ?? throw new AppUnauthorizedException("Email/phone or password is invalid");

            lockedUser.RecordLogin(DateTimeOffset.UtcNow);
            return await IssueTokensAsync(lockedUser, ipAddress, userAgent, ct);
        }, cancellationToken);

        await loginThrottle.ResetAsync(identifier, CancellationToken.None);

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
        var now = DateTimeOffset.UtcNow;
        var tokenHash = tokenService.HashToken(refreshToken);
        var existingToken = await refreshTokenRepository.GetByTokenHashAsync(tokenHash, cancellationToken);

        if (existingToken is null)
        {
            logger.LogWarning("Refresh token failed: token not found ({IpAddress})", ipAddress);
            throw new AppUnauthorizedException("Invalid refresh token");
        }

        if (existingToken.IsRevoked)
        {
            logger.LogWarning(
                "Refresh token reuse detected for user {UserId}; revoking active token chain ({IpAddress})",
                existingToken.UserId, ipAddress);

            var activeTokens = await refreshTokenRepository.GetActiveByUserIdAsync(existingToken.UserId, cancellationToken);
            foreach (var activeToken in activeTokens)
            {
                activeToken.Revoke(RevokedReason.Suspicious, now);
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);

            throw new AppUnauthorizedException("Refresh token has been revoked; please log in again");
        }

        if (existingToken.IsExpiredAt(now))
        {
            logger.LogWarning("Refresh token failed: token expired for user {UserId}", existingToken.UserId);
            throw new AppUnauthorizedException("Refresh token has expired");
        }

        var user = await userRepository.GetByIdAsync(existingToken.UserId, cancellationToken)
            ?? throw new AppUnauthorizedException("Invalid refresh token");

        if (!user.IsActive)
        {
            logger.LogWarning("Refresh token failed: user {UserId} is inactive", user.Id);
            throw new AppUnauthorizedException("Invalid refresh token");
        }

        var newRefreshToken = tokenService.GenerateRefreshToken();
        var newExpiresAt = now.Add(tokenService.RefreshTokenLifetime);
        var newRefreshTokenEntity = existingToken.RotateTo(tokenService.HashToken(newRefreshToken), newExpiresAt, ipAddress, userAgent, now);

        await refreshTokenRepository.AddAsync(newRefreshTokenEntity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Refresh token rotated for user {UserId}", user.Id);

        var (accessToken, accessTokenExpiresAt) = tokenService.GenerateAccessToken(user);

        return new AuthTokens(accessToken, accessTokenExpiresAt, newRefreshToken, newExpiresAt);
    }

    public async Task LogoutAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        var tokenHash = tokenService.HashToken(refreshToken);
        var existingToken = await refreshTokenRepository.GetByTokenHashAsync(tokenHash, cancellationToken);

        if (existingToken is null || existingToken.IsRevoked)
        {
            return;
        }

        existingToken.Revoke(RevokedReason.Logout, DateTimeOffset.UtcNow);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        logger.LogInformation("User {UserId} logged out", existingToken.UserId);
    }

    public async Task<AuthTokens> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        string? ipAddress,
        string? userAgent,
        CancellationToken cancellationToken = default)
    {
        var identifier = LoginThrottle.UserIdentifier(userId);
        var attempt = await loginThrottle.CheckAsync(identifier, ipAddress, cancellationToken);
        if (!attempt.Allowed)
        {
            logger.LogWarning("Password change refused: too many wrong current passwords ({UserId}, {IpAddress})", userId, ipAddress);
            throw new AppTooManyRequestsException(TooManyFailedLoginsMessage, attempt.RetryAfter);
        }

        var tokens = await unitOfWork.ExecuteInTransactionAsync<AuthTokens?>(async ct =>
        {
            var user = await userRepository.GetByIdForUpdateAsync(userId, ct)
                ?? throw new AppUnauthorizedException("Current user is not set on an authenticated request");

            if (!passwordHasher.Verify(request.CurrentPassword, user.PasswordHash))
            {
                return null;
            }

            user.ChangePassword(passwordHasher.Hash(request.NewPassword), DateTimeOffset.UtcNow);
            return await IssueTokensAsync(user, ipAddress, userAgent, ct);
        }, cancellationToken);

        if (tokens is null)
        {
            await loginThrottle.RecordFailureAsync(identifier, ipAddress, CancellationToken.None);
            logger.LogWarning("Password change failed: wrong current password ({UserId})", userId);
            throw new AppValidationException(
                WrongCurrentPasswordMessage,
                new Dictionary<string, string[]> { ["currentPassword"] = [WrongCurrentPasswordMessage] });
        }

        await loginThrottle.ResetAsync(identifier, CancellationToken.None);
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
        string? ipAddress,
        string? userAgent,
        CancellationToken cancellationToken = default)
    {
        var (accessToken, accessTokenExpiresAt) = tokenService.GenerateAccessToken(user);
        var now = DateTimeOffset.UtcNow;
        var refreshToken = tokenService.GenerateRefreshToken();
        var expiresAt = now.Add(tokenService.RefreshTokenLifetime);

        var refreshTokenEntity = RefreshToken.Issue(user.Id, tokenService.HashToken(refreshToken), expiresAt, ipAddress, userAgent, now);

        await refreshTokenRepository.AddAsync(refreshTokenEntity, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new AuthTokens(accessToken, accessTokenExpiresAt, refreshToken, expiresAt);
    }
}
