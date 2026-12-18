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
    public async Task<MessageDeliveryResult> SendEmailAsync(
        OutgoingEmail email, MessageKind kind, Guid? userId, CancellationToken cancellationToken = default)
    {
        // A rolled-back transaction would erase the log of a mail that did leave
        if (unitOfWork.HasActiveTransaction)
        {
            throw new InvalidOperationException("Send messages after the commit, outside any transaction");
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
            MessageBodyFormat.Html);

        if (options.Mode == EmailMode.DryRun)
        {
            // Recipient and subject only: the body carries verification links
            logger.LogInformation("Email simulated ({Kind}) to {Recipient}: {Subject}", kind, email.To, email.Subject);
            await RecordAsync(MessageDelivery.Simulated(envelope, attemptedAt, DateTimeOffset.UtcNow));
            return MessageDeliveryResult.Sent;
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
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sending {Kind} email to {Recipient} failed", kind, email.To);
            await RecordAsync(MessageDelivery.Failed(envelope, ex.Message, attemptedAt, DateTimeOffset.UtcNow));
            return MessageDeliveryResult.Failed;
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
    private async Task RecordAsync(MessageDelivery delivery)
    {
        try
        {
            await deliveries.AddAsync(delivery, CancellationToken.None);
            await unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex, "Could not log the {Channel} message {DeliveryId} to {Recipient}",
                delivery.Channel, delivery.Id, delivery.Recipient);
            unitOfWork.DiscardChanges();
        }
    }
}
