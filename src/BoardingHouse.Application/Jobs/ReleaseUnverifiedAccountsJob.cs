using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Application.Services.EmailVerification;
using Microsoft.Extensions.Options;

namespace BoardingHouse.Application.Jobs;

/// <summary>
/// Soft-deletes self-registered accounts that never verified their email and that nothing uses, so that someone who
/// registered with another person's email or phone does not keep it from its owner (the unique indexes on email / phone
/// ignore soft-deleted rows).
/// </summary>
public class ReleaseUnverifiedAccountsJob(
    IUserRepository userRepository,
    IEmailVerificationTokenRepository tokenRepository,
    IUnitOfWork unitOfWork,
    IUserCache userCache,
    ICurrentUserAccessor currentUserAccessor,
    IOptions<EmailVerificationOptions> options,
    ILogger<ReleaseUnverifiedAccountsJob> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        currentUserAccessor.IsSystemActor = true;

        var untouchedBefore = DateTimeOffset.UtcNow - options.Value.UnverifiedAccountRetention;
        var userIds = await userRepository.ListReleasableUnverifiedIdsAsync(untouchedBefore, cancellationToken);

        var released = 0;
        var failed = 0;

        foreach (var userId in userIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (await TryReleaseAsync(userId, untouchedBefore, cancellationToken))
                {
                    await userCache.InvalidateAsync(userId, cancellationToken);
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
    private Task<bool> TryReleaseAsync(Guid userId, DateTimeOffset untouchedBefore, CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var token = await tokenRepository.GetByUserIdForUpdateAsync(userId, ct);
            var user = await userRepository.GetByIdForUpdateAsync(userId, ct);

            if (user is null || !await userRepository.IsReleasableUnverifiedAsync(userId, untouchedBefore, ct))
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
