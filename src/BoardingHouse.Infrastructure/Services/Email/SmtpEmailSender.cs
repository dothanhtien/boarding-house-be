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

    public async Task<string?> SendAsync(OutgoingEmail email, CancellationToken cancellationToken = default)
    {
        var message = BuildMessage(email, emailOptions.Value);
        var smtp = smtpOptions.Value;

        // One connection per mail: a few mails an hour do not justify pooling a connection Gmail drops when idle
        using var client = new SmtpClient { Timeout = (int)Timeout.TotalMilliseconds };
        await client.ConnectAsync(smtp.Host, smtp.Port, ToSocketOptions(smtp.Security), cancellationToken);
        if (smtp.Username is { Length: > 0 } username)
        {
            await client.AuthenticateAsync(username, smtp.Password ?? "", cancellationToken);
        }

        await client.SendAsync(new SendRequest(message), cancellationToken);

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
