using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Text;
using MimeKit.Utils;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.Messaging;

namespace BoardingHouse.Infrastructure.Services.Email;

public sealed class SmtpEmailSender(IOptions<EmailOptions> emailOptions, IOptions<SmtpOptions> smtpOptions) : IEmailSender
{
    public const string OriginalRecipientHeader = "X-Original-To";
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    // Gmail blocks an account over its daily limit for up to 24 hours
    public static readonly TimeSpan DailyLimitDelay = TimeSpan.FromDays(1);
    public static readonly TimeSpan ThrottleDelay = TimeSpan.FromMinutes(15);

    public async Task<string?> SendAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
    {
        var message = BuildMessage(email, emailOptions.Value);
        var smtp = smtpOptions.Value;

        // One connection per mail: a few mails an hour do not justify pooling a connection Gmail drops when idle
        using var client = new SmtpClient { Timeout = (int)Timeout.TotalMilliseconds };
        try
        {
            await client.ConnectAsync(smtp.Host, smtp.Port, ToSocketOptions(smtp.Security), cancellationToken);
            if (smtp.Username is { Length: > 0 } username)
            {
                await client.AuthenticateAsync(username, smtp.Password ?? "", cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The mail was not offered yet: the failure says nothing about it
            throw new EmailProviderUnavailableException(ex.Message, IsDailyLimit(ex) ? DailyLimitDelay : ThrottleDelay, ex);
        }

        try
        {
            await client.SendAsync(new SendRequest(message), cancellationToken);
        }
        catch (SmtpCommandException ex) when (IsDailyLimit(ex))
        {
            throw new EmailProviderUnavailableException(ex.Message, DailyLimitDelay, ex);
        }
        catch (SmtpCommandException ex) when (IsThrottled(ex))
        {
            throw new EmailProviderUnavailableException(ex.Message, ThrottleDelay, ex);
        }

        try
        {
            await client.DisconnectAsync(quit: true, CancellationToken.None);
        }
        catch (Exception)
        {
            // The server already took the mail: failing here would log it as failed
        }

        return message.MessageId;
    }

    // Gmail: "550 5.4.5 Daily user sending limit exceeded"
    private static bool IsDailyLimit(Exception exception) => exception.Message.Contains("5.4.5", StringComparison.Ordinal);

    // Gmail: "421 4.7.0 Try again later"
    private static bool IsThrottled(SmtpCommandException exception) => (int)exception.StatusCode == 421;

    public static MimeMessage BuildMessage(OutgoingEmail email, EmailOptions options)
    {
        var from = new MailboxAddress(options.FromName, options.From);
        var message = new MimeMessage
        {
            Subject = email.Subject,
            MessageId = MimeUtils.GenerateMessageId(from.Domain),
            Body = new TextPart(TextFormat.Html) { Text = email.HtmlBody }
        };
        message.From.Add(from);
        message.To.Add(MailboxAddress.Parse(email.To));

        if (email.OriginalRecipient is not null)
        {
            message.Headers.Add(OriginalRecipientHeader, email.OriginalRecipient);
        }

        return message;
    }

    public static SecureSocketOptions ToSocketOptions(SmtpSecurity security) => security switch
    {
        SmtpSecurity.None => SecureSocketOptions.None,
        SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
        SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        _ => throw new ArgumentOutOfRangeException(nameof(security), security, null)
    };
}
