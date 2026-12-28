using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Jobs;

/// <summary>
/// Sends a new link to <c>email</c> if its account has not verified it yet: the "Verify" mail to a self-registered
/// user, the "Confirm" mail to one created by staff; does nothing otherwise. Enqueued by
/// <c>POST /api/auth/verify-email/resend</c> once its limits passed, and after every commit that staged a link
/// (registration, staff creating a user or tenant, email change).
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
            // Token, then user, like VerifyAsync; re-checked under the locks: the account may have been released since,
            // or its email changed, and the limits were charged to the address in the request
            verification = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                await tokenRepository.GetByUserIdForUpdateAsync(userId.Value, ct);
                var user = await userRepository.GetByIdForUpdateAsync(userId.Value, ct);

                if (user is not { EmailVerifiedAt: null } || !string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                var kind = user.EmailVerificationRequired ? MessageKind.EmailVerification : MessageKind.EmailConfirmation;
                return await emailVerificationService.StageAsync(user, kind, ct);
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
