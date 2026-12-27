using Microsoft.Extensions.Options;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Jobs;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.BackgroundJobs;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Services;

public class EmailVerificationService(
    IUserRepository userRepository,
    IEmailVerificationTokenRepository tokenRepository,
    IUnitOfWork unitOfWork,
    IMessageDispatcher messageDispatcher,
    IBackgroundJobQueue backgroundJobQueue,
    EmailLinkThrottle throttle,
    IOptions<EmailVerificationOptions> options,
    ILogger<EmailVerificationService> logger) : IEmailVerificationService
{
    public const string InvalidLinkMessage = "Verification link is invalid or expired";
    public const string TooManyEmailsMessage = "Too many verification emails, please try again later";
    public const string ThrottlePurpose = "email-verification";

    public async Task<VerificationEmail?> StageAsync(User user, MessageKind kind, CancellationToken cancellationToken = default)
    {
        if (user.Email is null || user.EmailVerifiedAt is not null)
        {
            return null;
        }

        var (token, hash) = VerificationTokens.Generate();
        var now = DateTimeOffset.UtcNow;

        var existing = await tokenRepository.GetByUserIdAsync(user.Id, cancellationToken);
        if (existing is null)
        {
            await tokenRepository.AddAsync(EmailVerificationToken.Issue(user.Id, user.Email, hash, now), cancellationToken);
        }
        else
        {
            existing.Reissue(user.Email, hash, now);
        }

        return new VerificationEmail(user.Id, user.Email, token, kind);
    }

    // Only logged: the caller has committed, failing now would turn a saved account into an error (a retry then hits
    // the duplicate check), and the user can still ask for a new link
    public void Queue(VerificationEmail email)
    {
        try
        {
            backgroundJobQueue.Enqueue<SendVerificationEmailJob>(job => job.RunAsync(email.Address, CancellationToken.None));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "{Kind} email for user {UserId} not queued", email.Kind, email.UserId);
        }
    }

    public async Task QueueAfterRegistrationAsync(
        VerificationEmail email, string? ipAddress, CancellationToken cancellationToken = default)
    {
        if (!(await throttle.TryAcquireAsync(ThrottlePurpose, options.Value.Limits, email.Address, ipAddress, cancellationToken)).Allowed)
        {
            logger.LogWarning(
                "Verification email not sent after registration: limit reached ({UserId}, {IpAddress})",
                email.UserId, ipAddress);
            return;
        }

        Queue(email);
    }

    public async Task SendAsync(VerificationEmail email, CancellationToken cancellationToken = default)
    {
        var link = EmailLinkLayout.BuildLink(options.Value.LinkUrl, email.Token);
        var result = await messageDispatcher.SendEmailAsync(
            EmailVerificationTemplates.Build(email, link), email.Kind, email.UserId, cancellationToken: cancellationToken);

        if (result != MessageDeliveryResult.Sent)
        {
            logger.LogWarning("{Kind} email for user {UserId} not sent: {Result}", email.Kind, email.UserId, result);
        }
    }

    public async Task VerifyAsync(VerifyEmailRequest request, CancellationToken cancellationToken = default)
    {
        var hash = VerificationTokens.Hash(request.Token);

        // Token, then user: the release job locks in the same order
        var userId = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var token = await tokenRepository.GetByTokenHashForUpdateAsync(hash, ct);
            var user = token is null ? null : await userRepository.GetByIdForUpdateAsync(token.UserId, ct);

            // Read after both locks: time spent waiting for them must not stretch the link's lifetime
            var now = DateTimeOffset.UtcNow;
            if (token is null || user is null || token.IsExpired(now) || !token.IsFor(user.Email))
            {
                throw new AppValidationException(InvalidLinkMessage);
            }

            user.VerifyEmail(now);
            tokenRepository.Remove(token);
            return user.Id;
        }, cancellationToken);

        logger.LogInformation("Email verified ({UserId})", userId);
    }

    public async Task ResendAsync(
        ResendVerificationEmailRequest request, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var email = EmailAddress.Create(request.Email).Value;

        var attempt = await throttle.TryAcquireAsync(ThrottlePurpose, options.Value.Limits, email, ipAddress, cancellationToken);
        if (!attempt.Allowed)
        {
            logger.LogWarning(
                "Verification email resend rejected: limit reached ({Email}, {IpAddress})", EmailAddress.Mask(email), ipAddress);
            throw new AppTooManyRequestsException(TooManyEmailsMessage, attempt.RetryAfter);
        }

        backgroundJobQueue.Enqueue<SendVerificationEmailJob>(job => job.RunAsync(email, CancellationToken.None));
    }
}
