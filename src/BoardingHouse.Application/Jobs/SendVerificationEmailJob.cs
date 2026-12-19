using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Jobs;

/// <summary>
/// Sends a new verification link to <c>email</c> if a self-registered user is still waiting for one; does nothing
/// otherwise. Enqueued by <c>POST /api/auth/verify-email/resend</c> once its limits passed.
/// </summary>
public class SendVerificationEmailJob(
    IUserRepository userRepository,
    IEmailVerificationService emailVerificationService,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<SendVerificationEmailJob> logger)
{
    public async Task RunAsync(string email, CancellationToken cancellationToken = default)
    {
        currentUserAccessor.IsSystemActor = true;

        var user = await userRepository.GetByEmailAsync(email, cancellationToken);
        if (user is null || !user.IsAwaitingEmailVerification)
        {
            return;
        }

        try
        {
            var verification = await emailVerificationService.StageAsync(user, MessageKind.EmailVerification, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            if (verification is not null)
            {
                await emailVerificationService.SendAsync(verification, cancellationToken);
            }
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueIndexNames.EmailVerificationTokenUserId)
        {
            logger.LogInformation("Verification email skipped: another resend issued the link first ({UserId})", user.Id);
        }
    }
}
