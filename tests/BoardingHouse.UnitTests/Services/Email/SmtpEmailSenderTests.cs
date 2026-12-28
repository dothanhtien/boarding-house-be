using System.Net;
using System.Net.Sockets;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using BoardingHouse.Application.Services.Email;
using BoardingHouse.Application.Services.Messaging;
using BoardingHouse.Infrastructure.Services.Email;

namespace BoardingHouse.UnitTests.Services.Email;

public class SmtpEmailSenderTests
{
    private static readonly EmailOptions Options = new()
    {
        Mode = EmailMode.Smtp, From = "no-reply@boarding-house.example", FromName = "Boarding House"
    };

    [Fact]
    public void BuildMessage_SetsSenderRecipientAndAMessageIdOnTheSenderDomain()
    {
        var message = SmtpEmailSender.BuildMessage(new OutgoingEmail("tenant@example.com", "Subject", "<p>body</p>"), Options);

        var from = Assert.IsType<MailboxAddress>(Assert.Single(message.From));
        Assert.Equal("Boarding House", from.Name);
        Assert.Equal("no-reply@boarding-house.example", from.Address);
        Assert.Equal("tenant@example.com", Assert.IsType<MailboxAddress>(Assert.Single(message.To)).Address);
        Assert.Equal("Subject", message.Subject);
        Assert.Equal("<p>body</p>", message.HtmlBody);
        Assert.EndsWith("@boarding-house.example", message.MessageId);
        Assert.False(message.Headers.Contains(SmtpEmailSender.OriginalRecipientHeader));
    }

    [Fact]
    public void BuildMessage_Redirected_CarriesTheOriginalRecipient()
    {
        var email = new OutgoingEmail("developer@example.com", "[DEV → tenant@example.com] Subject", "<p>body</p>")
        {
            OriginalRecipient = "tenant@example.com"
        };

        var message = SmtpEmailSender.BuildMessage(email, Options);

        Assert.Equal("tenant@example.com", message.Headers[SmtpEmailSender.OriginalRecipientHeader]);
    }

    [Theory]
    [InlineData(SmtpSecurity.None, SecureSocketOptions.None)]
    [InlineData(SmtpSecurity.StartTls, SecureSocketOptions.StartTls)]
    [InlineData(SmtpSecurity.SslOnConnect, SecureSocketOptions.SslOnConnect)]
    public void ToSocketOptions_MapsEverySecurityMode(SmtpSecurity security, SecureSocketOptions expected) =>
        Assert.Equal(expected, SmtpEmailSender.ToSocketOptions(security));

    [Theory]
    [InlineData("550 5.4.5 Daily user sending limit exceeded.", 24 * 60)]
    [InlineData("421 4.7.0 Try again later, closing connection.", 15)]
    public async Task SendAsync_ProviderRefusesEveryMail_TellsHowLongToWait(string reply, int minutes)
    {
        var exception = await Assert.ThrowsAsync<EmailProviderUnavailableException>(() => SendThroughServerAsync(reply));

        Assert.Equal(TimeSpan.FromMinutes(minutes), exception.RetryAfter);
    }

    [Fact]
    public async Task SendAsync_RefusedOnConnect_IsNotAFailureOfTheMail()
    {
        var exception = await Assert.ThrowsAsync<EmailProviderUnavailableException>(
            () => SendThroughServerAsync("250 OK", greeting: "421 4.7.0 Try again later, closing connection."));

        Assert.Equal(SmtpEmailSender.ThrottleDelay, exception.RetryAfter);
    }

    [Fact]
    public async Task SendAsync_MailboxRefused_ThrowsTheProviderError() =>
        Assert.IsType<SmtpCommandException>(
            await Record.ExceptionAsync(() => SendThroughServerAsync("550 5.1.1 The email account does not exist.")));

    // A one-connection SMTP server that accepts everything, then answers the mail body with the given reply
    private static async Task SendThroughServerAsync(string replyToData, string greeting = "220 smtp.test ESMTP")
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = ServeAsync(listener, greeting, replyToData);

        var sender = new SmtpEmailSender(
            Microsoft.Extensions.Options.Options.Create(Options),
            Microsoft.Extensions.Options.Options.Create(new SmtpOptions
            {
                Host = "127.0.0.1", Port = ((IPEndPoint)listener.LocalEndpoint).Port, Security = SmtpSecurity.None
            }));

        try
        {
            await sender.SendAsync(new OutgoingEmail("tenant@example.com", "Subject", "<p>body</p>"));
        }
        finally
        {
            await server.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static async Task ServeAsync(TcpListener listener, string greeting, string replyToData)
    {
        using var client = await listener.AcceptTcpClientAsync();
        await using var stream = client.GetStream();
        using var reader = new StreamReader(stream);
        await using var writer = new StreamWriter(stream) { NewLine = "\r\n", AutoFlush = true };

        await writer.WriteLineAsync(greeting);
        if (!greeting.StartsWith("220", StringComparison.Ordinal))
        {
            return;
        }

        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.StartsWith("EHLO", StringComparison.Ordinal))
            {
                await writer.WriteLineAsync("250-smtp.test");
                await writer.WriteLineAsync("250 ENHANCEDSTATUSCODES");
            }
            else if (line == "DATA")
            {
                await writer.WriteLineAsync("354 Go ahead");
                while (await reader.ReadLineAsync() is { } body && body != ".")
                {
                }

                await writer.WriteLineAsync(replyToData);
                return;
            }
            else
            {
                await writer.WriteLineAsync("250 2.0.0 OK");
            }
        }
    }
}
