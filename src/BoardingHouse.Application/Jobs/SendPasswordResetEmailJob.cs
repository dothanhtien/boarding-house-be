using Microsoft.Extensions.Options;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Application.Services.PasswordReset;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Jobs;

public class SendPasswordResetEmailJob(
    IUserRepository userRepository,
    IPasswordResetTokenRepository tokenRepository,
    IUnitOfWork unitOfWork,
    IMessageDispatcher messageDispatcher,
    ICurrentUserAccessor currentUserAccessor,
    IOptions<PasswordResetOptions> options,
    ILogger<SendPasswordResetEmailJob> logger)
{
    public async Task RunAsync(string email, CancellationToken cancellationToken = default)
    {
        currentUserAccessor.IsSystemActor = true;

        // Looked up here, not in the request: its response time would tell whether the email has an account
        var userId = (await userRepository.GetByEmailAsync(email, cancellationToken))?.Id;
        if (userId is null)
        {
            return;
        }

        string? token;
        try
        {
            // Token, then user, like PasswordResetService.ResetAsync; re-checked under the locks: the account may have
            // been disabled or its email changed since the request
            token = await unitOfWork.ExecuteInTransactionAsync<string?>(async ct =>
            {
                var existing = await tokenRepository.GetByUserIdForUpdateAsync(userId.Value, ct);
                var user = await userRepository.GetByIdForUpdateAsync(userId.Value, ct);

                if (user is not { IsActive: true, Email: { } address } || !string.Equals(address, email, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                var (raw, hash) = VerificationTokens.Generate();
                var now = DateTimeOffset.UtcNow;
                if (existing is null)
                {
                    await tokenRepository.AddAsync(PasswordResetToken.Issue(user.Id, address, hash, now), ct);
                }
                else
                {
                    existing.Reissue(address, hash, now);
                }

                return raw;
            }, cancellationToken);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueIndexNames.PasswordResetTokenUserId)
        {
            logger.LogInformation("Password reset email skipped: another request issued the link first ({UserId})", userId);
            return;
        }

        if (token is null)
        {
            return;
        }

        var result = await messageDispatcher.SendEmailAsync(
            PasswordResetTemplates.Build(email, options.Value.LinkUrl, token), MessageKind.PasswordReset, userId, cancellationToken: cancellationToken);

        if (result != MessageDeliveryResult.Sent)
        {
            logger.LogWarning("Password reset email for user {UserId} not sent: {Result}", userId, result);
        }
    }
}
