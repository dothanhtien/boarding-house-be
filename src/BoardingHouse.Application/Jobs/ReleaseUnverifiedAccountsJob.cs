using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.EmailVerification;
using Microsoft.Extensions.Options;

namespace BoardingHouse.Application.Jobs;

/// <summary>
/// Soft-deletes self-registered accounts whose email was never verified within
/// <c>EmailVerification:UnverifiedAccountRetention</c> and that nothing uses (never logged in, no lease, membership,
/// role or tenant profile), so that someone who registered with another person's email or phone does not keep it from
/// its owner. The unique indexes on email / phone ignore soft-deleted rows. Scheduled daily by
/// <c>RecurringJobRegistry</c>; each account is re-checked under its lock, in its own transaction.
/// </summary>
public class ReleaseUnverifiedAccountsJob(
    IUserRepository userRepository,
    IEmailVerificationTokenRepository tokenRepository,
    IUnitOfWork unitOfWork,
    ICurrentUserAccessor currentUserAccessor,
    IOptions<EmailVerificationOptions> options,
    ILogger<ReleaseUnverifiedAccountsJob> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        currentUserAccessor.IsSystemActor = true;

        var createdBefore = DateTimeOffset.UtcNow - options.Value.UnverifiedAccountRetention;
        var userIds = await userRepository.ListReleasableUnverifiedIdsAsync(createdBefore, cancellationToken);

        var released = 0;
        var failed = 0;

        foreach (var userId in userIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (await TryReleaseAsync(userId, createdBefore, cancellationToken))
                {
                    released++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                logger.LogError(ex, "Release unverified account failed ({UserId})", userId);
            }
            finally
            {
                unitOfWork.DiscardChanges();
            }
        }

        logger.LogInformation(
            "Release unverified accounts finished: {Released} released, {Skipped} skipped, {Failed} failed",
            released, userIds.Count - released - failed, failed);
    }

    // Token, then user: verifying an email locks in the same order, so a link opened right now either wins or waits
    private Task<bool> TryReleaseAsync(Guid userId, DateTimeOffset createdBefore, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var token = await tokenRepository.GetByUserIdForUpdateAsync(userId, ct);
            var user = await userRepository.GetByIdForUpdateAsync(userId, ct);

            if (user is null || !await userRepository.IsReleasableUnverifiedAsync(userId, createdBefore, ct))
            {
                return false;
            }

            if (token is not null)
            {
                tokenRepository.Remove(token);
            }

            userRepository.SoftDelete(user);
            logger.LogInformation("Unverified account released ({UserId})", userId);
            return true;
        }, cancellationToken);
}
