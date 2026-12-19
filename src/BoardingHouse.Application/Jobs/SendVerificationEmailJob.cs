using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Jobs;

/// <summary>
/// Sends a new verification link to <c>email</c> if a self-registered user is still waiting for one; does nothing
/// otherwise. Enqueued by <c>POST /api/auth/verify-email/resend</c> once its limits passed.
/// </summary>
public class SendVerificationEmailJob(
    IUserRepository userRepository,
    IEmailVerificationTokenRepository tokenRepository,
    IEmailVerificationService emailVerificationService,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<SendVerificationEmailJob> logger)
{
    public async Task RunAsync(string email, CancellationToken cancellationToken = default)
    {
        currentUserAccessor.IsSystemActor = true;

        var userId = (await userRepository.GetByEmailAsync(email, cancellationToken))?.Id;
        if (userId is null)
        {
            return;
        }

        VerificationEmail? verification;
        try
        {
            // Token, then user, like VerifyAsync; re-checked under the locks: the account may have been released since
            verification = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                await tokenRepository.GetByUserIdForUpdateAsync(userId.Value, ct);
                var user = await userRepository.GetByIdForUpdateAsync(userId.Value, ct);

                return user is { IsAwaitingEmailVerification: true }
                    ? await emailVerificationService.StageAsync(user, MessageKind.EmailVerification, ct)
                    : null;
            }, cancellationToken);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueIndexNames.EmailVerificationTokenUserId)
        {
            logger.LogInformation("Verification email skipped: another resend issued the link first ({UserId})", userId);
            return;
        }

        if (verification is not null)
        {
            await emailVerificationService.SendAsync(verification, cancellationToken);
        }
    }
}
