using Microsoft.Extensions.Options;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Domain.Messaging;

namespace BoardingHouse.Application.Services.Messaging;

public sealed class MessageDispatcher(
    IEmailSender emailSender,
    IMessageDeliveryRepository deliveries,
    IUnitOfWork unitOfWork,
    IOptions<EmailOptions> emailOptions,
    ILogger<MessageDispatcher> logger) : IMessageDispatcher
{
    public const string LogFailedError = "The simulated mail could not be logged";
    public const string CancelledError = "Cancelled before the provider confirmed the mail: delivery unknown";

    public async Task<MessageDeliveryResult> SendEmailAsync(
        OutgoingEmail email,
        MessageKind kind,
        Guid? userId,
        Guid? notificationId = null,
        CancellationToken cancellationToken = default)
    {
        // A rolled-back transaction would erase the log of a mail that did leave
        if (unitOfWork.HasActiveTransaction)
        {
            throw new InvalidOperationException("Send messages after the commit, outside any transaction");
        }

        // The log is saved through the caller's unit of work: it would commit, or on failure discard, unsaved changes
        if (unitOfWork.HasPendingChanges)
        {
            throw new InvalidOperationException("Send messages after the commit, with no unsaved changes");
        }

        var options = emailOptions.Value;
        if (options.Mode == EmailMode.Disabled)
        {
            return MessageDeliveryResult.Disabled;
        }

        var attemptedAt = DateTimeOffset.UtcNow;
        var envelope = new MessageEnvelope(
            MessageChannel.Email,
            kind,
            userId,
            email.To,
            options.From,
            email.Subject,
            email.HtmlBody,
            MessageBodyFormat.Html,
            NotificationId: notificationId);

        if (options.Mode == EmailMode.DryRun)
        {
            logger.LogInformation("Email simulated ({Kind}) to {Recipient}: {Subject}", kind, email.To, email.Subject);
            return await RecordAsync(MessageDelivery.Simulated(envelope, attemptedAt, DateTimeOffset.UtcNow))
                ? MessageDeliveryResult.Sent
                : MessageDeliveryResult.Failed(LogFailedError);
        }

        if (options.IsRedirecting)
        {
            envelope = envelope with { RedirectedTo = options.RedirectAllTo };
        }

        try
        {
            var providerMessageId = await emailSender.SendAsync(
                options.IsRedirecting ? Redirect(email, options.RedirectAllTo!) : email, cancellationToken);
            await RecordAsync(MessageDelivery.Sent(envelope, providerMessageId, attemptedAt, DateTimeOffset.UtcNow));
            return MessageDeliveryResult.Sent;
        }
        catch (OperationCanceledException)
        {
            // The mail may have left before the cancellation: keep a trace instead of no row at all
            await RecordAsync(MessageDelivery.Failed(envelope, CancelledError, attemptedAt, DateTimeOffset.UtcNow));
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Sending {Kind} email to {Recipient} failed", kind, email.To);
            var error = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
            await RecordAsync(MessageDelivery.Failed(envelope, error, attemptedAt, DateTimeOffset.UtcNow));
            return ex is EmailProviderUnavailableException unavailable
                ? MessageDeliveryResult.ProviderUnavailable(error, unavailable.RetryAfter)
                : MessageDeliveryResult.Failed(error);
        }
    }

    private static OutgoingEmail Redirect(OutgoingEmail email, string redirectTo) => email with
    {
        To = redirectTo,
        Subject = $"[DEV → {email.To}] {email.Subject}",
        OriginalRecipient = email.To
    };

    // Not cancellable: once the provider took the mail, its log must be written even if the caller gave up.
    // A failed write is only logged: the mail is gone, failing the caller would make it send again.
    private async Task<bool> RecordAsync(MessageDelivery delivery)
    {
        try
        {
            await deliveries.AddAsync(delivery, CancellationToken.None);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex, "Could not log the {Channel} message {DeliveryId} to {Recipient}",
                delivery.Channel, delivery.Id, delivery.Recipient);
            unitOfWork.DiscardChanges();
            return false;
        }
    }
}
