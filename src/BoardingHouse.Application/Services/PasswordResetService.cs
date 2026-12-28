using Microsoft.Extensions.Options;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Authentication;
using BoardingHouse.Application.Services.BackgroundJobs;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Application.Services.PasswordReset;
using BoardingHouse.Application.Services.Security;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.Services;

public class PasswordResetService(
    IUserRepository userRepository,
    IPasswordResetTokenRepository tokenRepository,
    IUnitOfWork unitOfWork,
    IPasswordHasher passwordHasher,
    IUserCache userCache,
    IBackgroundJobQueue backgroundJobQueue,
    EmailLinkThrottle throttle,
    LoginThrottle loginThrottle,
    IOptions<PasswordResetOptions> options,
    ILogger<PasswordResetService> logger) : IPasswordResetService
{
    public const string InvalidLinkMessage = "Password reset link is invalid or expired";
    public const string TooManyEmailsMessage = "Too many password reset emails, please try again later";
    public const string ThrottlePurpose = "password-reset";

    public async Task RequestAsync(ForgotPasswordRequest request, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var email = EmailAddress.Create(request.Email).Value;

        var attempt = await throttle.TryAcquireAsync(ThrottlePurpose, options.Value.Limits, email, ipAddress, cancellationToken);
        if (!attempt.Allowed)
        {
            logger.LogWarning(
                "Password reset request rejected: limit reached ({Email}, {IpAddress})", EmailAddress.Mask(email), ipAddress);
            throw new AppTooManyRequestsException(TooManyEmailsMessage, attempt.RetryAfter);
        }

        backgroundJobQueue.Enqueue<SendPasswordResetEmailJob>(job => job.RunAsync(email, CancellationToken.None));
    }

    public async Task ResetAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        var hash = VerificationTokens.Hash(request.Token);

        // Token, then user, like SendPasswordResetEmailJob
        var (userId, email, phone) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var token = await tokenRepository.GetByTokenHashForUpdateAsync(hash, ct);
            var user = token is null ? null : await userRepository.GetByIdForUpdateAsync(token.UserId, ct);

            // Read after both locks: time spent waiting for them must not stretch the link's lifetime
            var now = DateTimeOffset.UtcNow;
            if (token is null
                || user is not { IsActive: true, Email: { } address }
                || token.IsExpired(now)
                || !token.IsFor(address)
                || token.IsOutdatedBy(user.PasswordChangedAt))
            {
                throw new AppValidationException(InvalidLinkMessage);
            }

            user.ResetPassword(passwordHasher.Hash(request.Password), now);
            tokenRepository.Remove(token);
            return (user.Id, address, user.Phone);
        }, cancellationToken);

        await userCache.InvalidateAsync(userId, CancellationToken.None);

        foreach (var identifier in new[] { email, phone, LoginThrottle.UserIdentifier(userId) }.OfType<string>())
        {
            await loginThrottle.ResetAsync(identifier, CancellationToken.None);
        }

        logger.LogInformation("Password reset ({UserId})", userId);
    }
}
